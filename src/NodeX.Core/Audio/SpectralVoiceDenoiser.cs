namespace NodeX.Core.Audio;

/// <summary>
/// Pure-managed 8 kHz mono transmit voice isolator and impulse noise blanker:
/// <list type="number">
/// <item>Time-domain impulse / transient blanker (clamps short electrical clicks, dash taps, or turn-signal ticks without touching plosives).</item>
/// <item>256-point STFT overlap-add (128-sample hop, 50% COLA sqrt-Hann) with IMCRA-style minima-controlled noise PSD tracking and Ephraim-Malah MMSE-LSA gain.</item>
/// <item>Per-frame <see cref="VoiceProbability"/> (<c>0..1</c>) so downstream AGC and downward expanders track real speech instead of cabin roar.</item>
/// </list>
/// Zero heap allocations in <see cref="Process"/>. Single-threaded: call from the capture thread only.
/// </summary>
internal sealed class SpectralVoiceDenoiser
{
    public const int FftSize = 256;
    public const int HopSize = 128;
    public const int BinCount = FftSize / 2 + 1; // 129 bins, 31.25 Hz/bin at 8 kHz

    // Voice band: ~312 Hz (bin 10) to 3000 Hz (bin 96)
    private const int VoiceBinMin = 10;
    private const int VoiceBinMax = 96;

    // 96-sample pre-fill guarantees zero underruns for consecutive 160-sample frames:
    // 96 + 160 = 256 -> 2 hops (0..128, 128..256), or:
    // 160 -> out 96+128=224 -> consume 160 -> 64; +128 -> 192 -> consume 160 -> 32; +128 -> 160 -> consume 160 -> 0; +256 -> 256 -> consume 160 -> 96.
    private const int PreSeedZeros = 96;
    private const int SubwindowHops = 40; // 40 * 16 ms = 640 ms per minima subwindow
    private const double NoiseFloorMin = 1e-6;
    private const double VoiceBandGainFloor = 0.20; // about -14 dB: speech is reduced, never erased

    // Precomputed FFT tables
    private static readonly double[] SqrtHann = BuildSqrtHann();
    private static readonly int[] BitRev = BuildBitReverse();
    private static readonly double[] TwiddleCos = BuildTwiddleCos();
    private static readonly double[] TwiddleSin = BuildTwiddleSin();

    // Stage A: impulse blanker state
    private double _env = 200.0;
    private double _prevSample;
    private int _spikeRun;

    // Stage B: STFT overlap-add FIFOs
    private readonly float[] _inBuf = new float[FftSize + HopSize]; // up to 384 samples
    private int _inCount;
    private readonly float[] _prevHalf = new float[HopSize];
    private readonly float[] _olaTail = new float[HopSize];
    private readonly float[] _outBuf = new float[FftSize * 2]; // 512 samples
    private int _outCount;

    // FFT scratch buffers
    private readonly double[] _re = new double[FftSize];
    private readonly double[] _im = new double[FftSize];

    // Stage C: IMCRA noise tracker + MMSE-LSA state
    private readonly double[] _power = new double[BinCount];
    private readonly double[] _smoothPower = new double[BinCount];
    private readonly double[] _minCur = new double[BinCount];
    private readonly double[] _minPrev = new double[BinCount];
    private readonly double[] _noisePsd = new double[BinCount];
    private readonly double[] _spp = new double[BinCount];
    private readonly double[] _prevGain = new double[BinCount];
    private readonly double[] _prevPower = new double[BinCount];
    private readonly double[] _seedScratch = new double[17]; // +-8 bin neighborhood

    private int _hopCount;
    private int _subwindowHop;

    public SpectralVoiceDenoiser()
    {
        Reset();
    }

    /// <summary>Test seam: when true, bypasses spectral gain attenuation to verify exact COLA unity reconstruction.</summary>
    internal bool BypassSpectralGain { get; set; }

    /// <summary>Smoothed frame-level probability (<c>0..1</c>) that voiced speech is present.</summary>
    public double VoiceProbability { get; private set; }

    public void Reset()
    {
        _env = 200.0;
        _prevSample = 0;
        _spikeRun = 0;

        Array.Clear(_inBuf);
        _inCount = 0;
        Array.Clear(_prevHalf);
        Array.Clear(_olaTail);
        Array.Clear(_outBuf);
        _outCount = PreSeedZeros;

        Array.Clear(_power);
        Array.Clear(_smoothPower);
        Array.Clear(_minCur);
        Array.Clear(_minPrev);
        Array.Clear(_noisePsd);
        Array.Clear(_spp);
        Array.Fill(_prevGain, 1.0);
        Array.Clear(_prevPower);

        _hopCount = 0;
        _subwindowHop = 0;
        VoiceProbability = 0;
    }

    /// <summary>
    /// Processes one frame in place (PCM16-scaled floats, nominal range -32768..32767).
    /// Frame length may be any size up to 256 samples (typically 160 at 8 kHz / 20 ms).
    /// </summary>
    public void Process(Span<float> frame)
    {
        if (frame.IsEmpty) return;

        int n = frame.Length;

        // 1. Stage A: Time-domain impulse / transient noise blanker
        for (int i = 0; i < n; i++)
        {
            double x = frame[i];
            double absX = Math.Abs(x);
            double slew = Math.Abs(x - _prevSample);

            double ampThresh = Math.Max(_env * 6.0, 2400.0);
            double slewThresh = Math.Max(_env * 5.0, 2200.0);

            if (absX > ampThresh && slew > slewThresh && _spikeRun < 6)
            {
                _spikeRun++;
                double maxStep = Math.Max(_env * 2.5, 1200.0);
                double clamped = _prevSample + Math.CopySign(maxStep, x - _prevSample);
                frame[i] = (float)clamped;
                _prevSample = clamped;
                // Update envelope slowly even during clamped samples so sustained high-frequency tones adapt
                _env = Math.Max(200.0, _env + 0.02 * (absX - _env));
                continue;
            }

            _spikeRun = 0;
            _prevSample = x;
            // Fast attack (~1 ms => alpha 0.12 at 8 kHz), slower decay (~25 ms => alpha 0.005)
            double alpha = absX > _env ? 0.12 : 0.005;
            _env = Math.Max(200.0, _env + alpha * (absX - _env));
        }

        // 2. Stage B: Feed input FIFO and run 128-sample STFT hops
        int space = _inBuf.Length - _inCount;
        int toCopy = Math.Min(n, space);
        frame[..toCopy].CopyTo(_inBuf.AsSpan(_inCount));
        _inCount += toCopy;

        while (_inCount >= HopSize)
        {
            ProcessHop(_inBuf.AsSpan(0, HopSize));
            int rem = _inCount - HopSize;
            if (rem > 0)
                Array.Copy(_inBuf, HopSize, _inBuf, 0, rem);
            _inCount = rem;
        }

        // Handle rare case where caller passed > _inBuf.Length (should not happen at 20 ms = 160 samples)
        if (toCopy < n)
        {
            int leftover = n - toCopy;
            frame[toCopy..].CopyTo(_inBuf.AsSpan(_inCount));
            _inCount += leftover;
            while (_inCount >= HopSize)
            {
                ProcessHop(_inBuf.AsSpan(0, HopSize));
                int rem = _inCount - HopSize;
                if (rem > 0)
                    Array.Copy(_inBuf, HopSize, _inBuf, 0, rem);
                _inCount = rem;
            }
        }

        // 3. Drain exactly n samples from output FIFO
        if (_outCount >= n)
        {
            _outBuf.AsSpan(0, n).CopyTo(frame);
            int rem = _outCount - n;
            if (rem > 0)
                Array.Copy(_outBuf, n, _outBuf, 0, rem);
            _outCount = rem;
        }
        else
        {
            // Should not occur with PreSeedZeros == 96 and n == 160, but guard safely
            int avail = _outCount;
            if (avail > 0)
                _outBuf.AsSpan(0, avail).CopyTo(frame[..avail]);
            frame[avail..].Clear();
            _outCount = 0;
        }
    }

    private void ProcessHop(ReadOnlySpan<float> newHalf)
    {
        // Assemble 256-sample analysis window: [_prevHalf (128), newHalf (128)]
        for (int i = 0; i < HopSize; i++)
        {
            _re[i] = _prevHalf[i] * SqrtHann[i];
            _im[i] = 0.0;
        }
        for (int i = 0; i < HopSize; i++)
        {
            _re[HopSize + i] = newHalf[i] * SqrtHann[HopSize + i];
            _im[HopSize + i] = 0.0;
            _prevHalf[i] = newHalf[i];
        }

        Fft(_re, _im, inverse: false);

        if (!BypassSpectralGain)
        {
            ApplySpectralGain();
        }
        else
        {
            VoiceProbability = 0;
        }

        Fft(_re, _im, inverse: true);

        // Synthesis window + 50% overlap-add
        if (_outCount + HopSize <= _outBuf.Length)
        {
            for (int i = 0; i < HopSize; i++)
            {
                double firstHalf = _re[i] * SqrtHann[i] + _olaTail[i];
                _outBuf[_outCount + i] = (float)firstHalf;
                _olaTail[i] = (float)(_re[HopSize + i] * SqrtHann[HopSize + i]);
            }
            _outCount += HopSize;
        }
    }

    private void ApplySpectralGain()
    {
        // Normalize power to PCM16^2 scale by dividing by FftSize (Parseval)
        const double scale = 1.0 / FftSize;
        for (int k = 0; k < BinCount; k++)
        {
            double re = _re[k];
            double im = _im[k];
            _power[k] = (re * re + im * im) * scale;
        }

        if (_hopCount == 0)
        {
            // Cross-frequency median over +-8 bins locks in broadband noise immediately
            // without absorbing narrowband speech harmonics.
            for (int k = 0; k < BinCount; k++)
            {
                int lo = Math.Max(0, k - 8);
                int hi = Math.Min(BinCount - 1, k + 8);
                int count = hi - lo + 1;
                for (int j = 0; j < count; j++)
                    _seedScratch[j] = _power[lo + j];
                Array.Sort(_seedScratch, 0, count);
                double valley = Math.Max(NoiseFloorMin, _seedScratch[count / 2]);
                _noisePsd[k] = valley;
                _smoothPower[k] = valley;
                _minCur[k] = valley;
                _minPrev[k] = valley;
            }
        }
        else
        {
            // Smooth power and track two-subwindow running minimum
            for (int k = 0; k < BinCount; k++)
            {
                double s = 0.8 * _smoothPower[k] + 0.2 * _power[k];
                _smoothPower[k] = s;
                if (s < _minCur[k]) _minCur[k] = s;
            }

            if (++_subwindowHop >= SubwindowHops)
            {
                _subwindowHop = 0;
                for (int k = 0; k < BinCount; k++)
                {
                    _minPrev[k] = _minCur[k];
                    _minCur[k] = _smoothPower[k];
                }
            }

            // Update per-bin speech presence probability and noise PSD
            for (int k = 0; k < BinCount; k++)
            {
                double sMin = Math.Min(_minCur[k], _minPrev[k]);
                double ratio = _smoothPower[k] / Math.Max(2.4 * sMin, NoiseFloorMin);
                double thresh = (k >= VoiceBinMin && k <= VoiceBinMax) ? 2.2 : 3.0;
                double instantP = Math.Clamp((ratio - 1.2) / (thresh - 1.2), 0.0, 1.0);
                double p = 0.7 * _spp[k] + 0.3 * instantP;
                _spp[k] = p;

                if (_hopCount < 4 && _power[k] < _noisePsd[k])
                {
                    // Gently adapt downward during initial frames if quieter frames arrive
                    _noisePsd[k] = Math.Max(NoiseFloorMin, 0.5 * _noisePsd[k] + 0.5 * _power[k]);
                }
                else if (_power[k] < _noisePsd[k])
                {
                    _noisePsd[k] = Math.Max(NoiseFloorMin, 0.75 * _noisePsd[k] + 0.25 * _power[k]);
                }
                else
                {
                    double alphaEff = 0.85 + 0.15 * p;
                    _noisePsd[k] = Math.Max(NoiseFloorMin, alphaEff * _noisePsd[k] + (1.0 - alphaEff) * _power[k]);
                }
            }
        }

        // Ephraim-Malah MMSE-LSA gain per bin + frame-level voice activity metrics
        double voiceEnergy = 0.0;
        double smoothVoiceEnergy = 0.0;
        double weightedSpp = 0.0;
        double logSum = 0.0;
        int voiceBins = VoiceBinMax - VoiceBinMin + 1;

        for (int k = 0; k < BinCount; k++)
        {
            double y = _power[k];
            double lambda = Math.Max(_noisePsd[k], NoiseFloorMin);
            double gamma = Math.Min(y / lambda, 1000.0);

            double xi;
            if (_hopCount == 0)
            {
                xi = Math.Max(gamma - 1.0, 0.002);
            }
            else
            {
                double prevTerm = (_prevGain[k] * _prevGain[k] * _prevPower[k]) / lambda;
                xi = Math.Max(0.98 * prevTerm + 0.02 * Math.Max(gamma - 1.0, 0.0), 0.002);
            }

            double xiRatio = xi / (1.0 + xi);
            double v = xiRatio * gamma;
            double gLsa = xiRatio * Math.Exp(0.5 * ExpIntE1(v));

            // Soft-decision SPP weighting attenuates noise-only bins while keeping speech bins transparent
            double pBin = _spp[k];
            bool inVoiceBand = k >= VoiceBinMin && k <= VoiceBinMax;
            double gMin = inVoiceBand ? VoiceBandGainFloor : 0.04;
            double gMax = inVoiceBand ? 1.0 : 0.85;
            double g = Math.Clamp(gLsa * (0.15 + 0.85 * pBin), gMin, gMax);

            _prevGain[k] = g;
            _prevPower[k] = y;

            // Apply gain to positive and mirrored negative frequency bins
            _re[k] *= g;
            _im[k] *= g;
            if (k > 0 && k < FftSize / 2)
            {
                int mirror = FftSize - k;
                _re[mirror] *= g;
                _im[mirror] *= g;
            }

            if (inVoiceBand)
            {
                voiceEnergy += y;
                weightedSpp += y * pBin;
                double sy = Math.Max(_smoothPower[k], NoiseFloorMin);
                smoothVoiceEnergy += sy;
                logSum += Math.Log(sy);
            }
        }

        // Compute frame-level VoiceProbability (0..1) using smoothed spectral flatness
        double meanVoicePower = voiceEnergy / voiceBins;
        double voiceRms = Math.Sqrt(meanVoicePower);
        double instantVoice;
        if (voiceRms < 20.0 || voiceEnergy <= 1e-6)
        {
            instantVoice = 0.0;
        }
        else
        {
            double rawSpp = weightedSpp / voiceEnergy;
            double meanSmooth = smoothVoiceEnergy / voiceBins;
            double geomMean = Math.Exp(logSum / voiceBins);
            double flatness = Math.Clamp(geomMean / Math.Max(meanSmooth, NoiseFloorMin), 0.0, 1.0);
            // Smoothed broadband noise has flatness ~0.85+; harmonic speech has flatness < 0.35
            double harmonicFactor = Math.Clamp((0.72 - flatness) / 0.42, 0.0, 1.0);
            instantVoice = Math.Clamp(rawSpp * harmonicFactor, 0.0, 1.0);
        }

        double vpAlpha = instantVoice > VoiceProbability ? 0.6 : 0.15;
        VoiceProbability = Math.Clamp(VoiceProbability + vpAlpha * (instantVoice - VoiceProbability), 0.0, 1.0);

        _hopCount++;
    }

    /// <summary>
    /// Exponential integral E1(v) = integral_v^inf (exp(-t)/t) dt using Abramowitz &amp; Stegun 5.1.53 / 5.1.56.
    /// </summary>
    private static double ExpIntE1(double v)
    {
        if (v < 1e-9) return 20.14; // -ln(1e-9) - gamma
        if (v > 40.0) return 0.0;

        if (v <= 1.0)
        {
            // A&S 5.1.53: E1(x) + ln(x) = a0 + a1*x + a2*x^2 + a3*x^3 + a4*x^4 + a5*x^5
            double poly = -0.57721566
                          + v * (0.99999193
                          + v * (-0.24991055
                          + v * (0.05519968
                          + v * (-0.00976004
                          + v * 0.00107857))));
            return poly - Math.Log(v);
        }

        // A&S 5.1.56: x * exp(x) * E1(x) = (x^4 + a1*x^3 + a2*x^2 + a3*x + a4) / (x^4 + b1*x^3 + b2*x^2 + b3*x + b4)
        double num = v * (v * (v * (v + 8.5733287401) + 18.0590169730) + 8.6347608925) + 0.2677737343;
        double den = v * (v * (v * (v + 9.5733223454) + 25.6329561486) + 21.0996530827) + 3.9584969228;
        return (num / den) * Math.Exp(-v) / v;
    }

    // ----- In-place Radix-2 Cooley-Tukey FFT -----

    private static void Fft(double[] re, double[] im, bool inverse)
    {
        for (int i = 0; i < FftSize; i++)
        {
            int j = BitRev[i];
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        int twiddleBase = 0;
        for (int len = 2; len <= FftSize; len <<= 1)
        {
            int half = len >> 1;
            for (int i = 0; i < FftSize; i += len)
            {
                for (int k = 0; k < half; k++)
                {
                    int idx = twiddleBase + k;
                    double wr = TwiddleCos[idx];
                    double wi = inverse ? -TwiddleSin[idx] : TwiddleSin[idx];

                    int even = i + k;
                    int odd = even + half;
                    double tr = wr * re[odd] - wi * im[odd];
                    double ti = wr * im[odd] + wi * re[odd];

                    re[odd] = re[even] - tr;
                    im[odd] = im[even] - ti;
                    re[even] += tr;
                    im[even] += ti;
                }
            }
            twiddleBase += half;
        }

        if (inverse)
        {
            const double invN = 1.0 / FftSize;
            for (int i = 0; i < FftSize; i++)
            {
                re[i] *= invN;
                im[i] *= invN;
            }
        }
    }

    private static double[] BuildSqrtHann()
    {
        var w = new double[FftSize];
        for (int n = 0; n < FftSize; n++)
        {
            double hann = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * n / FftSize));
            w[n] = Math.Sqrt(hann);
        }
        return w;
    }

    private static int[] BuildBitReverse()
    {
        var rev = new int[FftSize];
        int bits = 8; // log2(256)
        for (int i = 0; i < FftSize; i++)
        {
            int r = 0;
            int x = i;
            for (int b = 0; b < bits; b++)
            {
                r = (r << 1) | (x & 1);
                x >>= 1;
            }
            rev[i] = r;
        }
        return rev;
    }

    private static double[] BuildTwiddleCos()
    {
        var cos = new double[FftSize - 1];
        int pos = 0;
        for (int len = 2; len <= FftSize; len <<= 1)
        {
            int half = len >> 1;
            double step = -2.0 * Math.PI / len;
            for (int k = 0; k < half; k++)
                cos[pos++] = Math.Cos(step * k);
        }
        return cos;
    }

    private static double[] BuildTwiddleSin()
    {
        var sin = new double[FftSize - 1];
        int pos = 0;
        for (int len = 2; len <= FftSize; len <<= 1)
        {
            int half = len >> 1;
            double step = -2.0 * Math.PI / len;
            for (int k = 0; k < half; k++)
                sin[pos++] = Math.Sin(step * k);
        }
        return sin;
    }
}
