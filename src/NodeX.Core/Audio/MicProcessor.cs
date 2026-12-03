namespace NodeX.Core.Audio;

/// <summary>
/// Transmit-audio clean-up applied to each 20 ms microphone frame before G.711 encoding:
/// voice-band filtering (high-pass + optional low-pass), optional in-app spectral voice isolation
/// &amp; impulse blanking (<see cref="MicNoiseReductionMode.Strong"/>), an adaptive noise-floor downward
/// expander (<see cref="MicNoiseReductionMode.Standard"/> / <see cref="MicNoiseReductionMode.Strong"/>),
/// voice-aware automatic gain control, and a soft limiter.
/// Single-threaded for <see cref="Process"/> and <see cref="Reset"/> (capture thread only); option
/// properties (<see cref="HighPass"/>, <see cref="AutoGain"/>, <see cref="NoiseReduction"/>) are thread-safe.
/// </summary>
public sealed class MicProcessor
{
    private const int SubwindowFrames = 40; // 40 * 20 ms = 800 ms per noise-floor subwindow
    private const int ExpanderHoldFrames = 8; // 8 * 20 ms = 160 ms hangover

    // Noise reduction may turn pauses down, but never so far that speech it misjudges is lost on air.
    private const double MaxExpanderCutDb = 6.0;

    private readonly MicProcessorOptions _o;

    // Precomputed biquad coefficients (RBJ cookbook, direct form I)
    private readonly BiquadCoeffs _hpfDefault;
    private readonly BiquadCoeffs _hpfStrong;
    private readonly BiquadCoeffs _lpfStandard;
    private readonly BiquadCoeffs _lpfStrong;

    // Biquad filter states
    private double _hx1, _hx2, _hy1, _hy2;
    private double _lx1, _lx2, _ly1, _ly2;

    // Thread-safe live options
    private bool _highPass;
    private bool _autoGain;
    private int _noiseReduction;
    private int _noiseModeDirty;

    // Spectral denoiser (allocated once on demand)
    private SpectralVoiceDenoiser? _denoiser;

    // Adaptive noise floor, downward expander, and AGC state
    private double _gainDb;
    private double _expanderGainDb;
    private double _prevTotalGainDb;
    private double _noiseFloorDb = -60.0;
    private bool _noiseFloorSeeded;
    private double _subMinCur = -20.0;
    private double _subMinPrev = -20.0;
    private int _subFrameCount;
    private int _holdFrames;
    private double _voiceProbability;

    private readonly float[] _work = new float[AudioFormat.SamplesPerFrame];

    public MicProcessor(MicProcessorOptions? options = null)
    {
        _o = options ?? new MicProcessorOptions();
        _highPass = _o.HighPass;
        _autoGain = _o.AutoGain;
        _noiseReduction = (int)MicNoiseReductionPolicy.Sanitize(_o.NoiseReduction);

        _hpfDefault = CreateHighPass(_o.HighPassHz);
        _hpfStrong = CreateHighPass(Math.Max(_o.HighPassHz, 350.0));
        _lpfStandard = CreateLowPass(3100.0);
        _lpfStrong = CreateLowPass(2900.0);
    }

    /// <summary>Whether the high-pass rumble filter is enabled. Thread-safe.</summary>
    public bool HighPass
    {
        get => Volatile.Read(ref _highPass);
        set => Volatile.Write(ref _highPass, value);
    }

    /// <summary>Whether automatic level control is enabled. Thread-safe.</summary>
    public bool AutoGain
    {
        get => Volatile.Read(ref _autoGain);
        set => Volatile.Write(ref _autoGain, value);
    }

    /// <summary>Active transmit noise reduction mode. Thread-safe.</summary>
    public MicNoiseReductionMode NoiseReduction
    {
        get => (MicNoiseReductionMode)Volatile.Read(ref _noiseReduction);
        set
        {
            int next = (int)MicNoiseReductionPolicy.Sanitize(value);
            if (Interlocked.Exchange(ref _noiseReduction, next) != next)
                Volatile.Write(ref _noiseModeDirty, 1);
        }
    }

    /// <summary>Current automatic gain in dB (for diagnostics and tests).</summary>
    public double CurrentGainDb => _gainDb;

    /// <summary>Current estimated background noise floor in dBFS (for diagnostics and tests).</summary>
    public double CurrentNoiseFloorDb => _noiseFloorDb;

    /// <summary>Current voice probability (<c>0..1</c>) in <see cref="MicNoiseReductionMode.Strong"/>.</summary>
    public double CurrentVoiceProbability => _voiceProbability;

    public void Reset()
    {
        _hx1 = _hx2 = _hy1 = _hy2 = 0;
        _lx1 = _lx2 = _ly1 = _ly2 = 0;
        _gainDb = 0;
        _expanderGainDb = 0;
        _prevTotalGainDb = 0;
        _noiseFloorDb = -60.0;
        _noiseFloorSeeded = false;
        _subMinCur = -20.0;
        _subMinPrev = -20.0;
        _subFrameCount = 0;
        _holdFrames = 0;
        _voiceProbability = 0;
        _denoiser?.Reset();
        Volatile.Write(ref _noiseModeDirty, 0);
    }

    /// <summary>Processes one frame in place. Frames of any length are accepted (up to 20 ms worth).</summary>
    public void Process(Span<short> frame)
    {
        if (frame.IsEmpty) return;

        if (Interlocked.Exchange(ref _noiseModeDirty, 0) != 0)
            ResetNoiseState();

        int n = Math.Min(frame.Length, _work.Length);
        var mode = NoiseReduction;
        bool useHpf = HighPass;
        bool useAutoGain = AutoGain;

        // 1. Voice-band filtering (HPF + optional LPF in Standard/Strong)
        var hpf = mode == MicNoiseReductionMode.Strong ? _hpfStrong : _hpfDefault;
        bool useLpf = mode != MicNoiseReductionMode.Off;
        var lpf = mode == MicNoiseReductionMode.Strong ? _lpfStrong : _lpfStandard;

        for (int i = 0; i < n; i++)
        {
            double x = frame[i];
            double y = useHpf
                ? hpf.B0 * x + hpf.B1 * _hx1 + hpf.B2 * _hx2 - hpf.A1 * _hy1 - hpf.A2 * _hy2
                : x;
            _hx2 = _hx1; _hx1 = x;
            _hy2 = _hy1; _hy1 = y;

            if (useLpf)
            {
                double z = lpf.B0 * y + lpf.B1 * _lx1 + lpf.B2 * _lx2 - lpf.A1 * _ly1 - lpf.A2 * _ly2;
                _lx2 = _lx1; _lx1 = y;
                _ly2 = _ly1; _ly1 = z;
                y = z;
            }

            _work[i] = (float)y;
        }

        if (!useLpf)
            _lx1 = _lx2 = _ly1 = _ly2 = 0;

        double inputRmsDb = RmsDbFs(_work.AsSpan(0, n));

        // 2. Spectral voice isolator + impulse blanker (Strong only)
        if (mode == MicNoiseReductionMode.Strong)
        {
            _denoiser ??= new SpectralVoiceDenoiser();
            _denoiser.Process(_work.AsSpan(0, n));
            _voiceProbability = _denoiser.VoiceProbability;
        }
        else
        {
            _voiceProbability = 0;
        }

        // Compute frame RMS after filtering / denoising
        double rmsDb = RmsDbFs(_work.AsSpan(0, n));

        // 3. Adaptive noise-floor tracker & downward expander
        bool isSpeech;
        if (mode == MicNoiseReductionMode.Off)
        {
            isSpeech = rmsDb > _o.GateDbfs;
            _expanderGainDb = 0;
        }
        else if (mode == MicNoiseReductionMode.Standard)
        {
            UpdateNoiseFloorStandard(n, rmsDb);
            double speechGateDb = Math.Max(_o.GateDbfs, _noiseFloorDb + 6.0);
            isSpeech = rmsDb > speechGateDb;

            double targetExpDb;
            if (isSpeech)
            {
                _holdFrames = ExpanderHoldFrames;
                targetExpDb = 0;
            }
            else if (_holdFrames > 0)
            {
                _holdFrames--;
                targetExpDb = 0;
            }
            else
            {
                double deficit = Math.Max(0.0, speechGateDb - rmsDb);
                targetExpDb = -Math.Clamp(deficit * 1.5 + 2.0, 0.0, MaxExpanderCutDb);
            }

            double expRate = targetExpDb > _expanderGainDb ? 0.55 : 0.15;
            _expanderGainDb += (targetExpDb - _expanderGainDb) * expRate;
        }
        else // Strong
        {
            // The gate looks at the level before isolation: judging the isolated level would let
            // heavy suppression of a quiet voice also withhold the gain that brings it back.
            isSpeech = inputRmsDb > _o.GateDbfs && _voiceProbability >= 0.40;
            if (!isSpeech && rmsDb > -120.0)
            {
                if (!_noiseFloorSeeded)
                {
                    _noiseFloorDb = Math.Clamp(rmsDb, -65.0, -20.0);
                    _noiseFloorSeeded = true;
                }
                else
                {
                    double nfRate = rmsDb < _noiseFloorDb ? 0.20 : 0.05;
                    _noiseFloorDb = Math.Clamp(_noiseFloorDb + nfRate * (rmsDb - _noiseFloorDb), -65.0, -20.0);
                }
            }

            double targetExpDb;
            if (isSpeech)
            {
                _holdFrames = ExpanderHoldFrames;
                targetExpDb = 0;
            }
            else if (_holdFrames > 0)
            {
                _holdFrames--;
                targetExpDb = 0;
            }
            else
            {
                double factor = Math.Clamp(1.0 - (_voiceProbability / 0.40), 0.0, 1.0);
                targetExpDb = -MaxExpanderCutDb * factor;
            }

            double expRate = targetExpDb > _expanderGainDb ? 0.55 : 0.15;
            _expanderGainDb += (targetExpDb - _expanderGainDb) * expRate;
        }

        // 4. Voice-aware AGC: only boost/track speech; relax toward 0 dB on pauses/cabin noise
        if (useAutoGain)
        {
            if (isSpeech)
            {
                double wanted = Math.Clamp(_o.TargetRmsDbfs - rmsDb, _o.MinGainDb, _o.MaxGainDb);
                double rate = wanted < _gainDb ? _o.AttackPerFrame : _o.ReleasePerFrame;
                _gainDb += (wanted - _gainDb) * rate;
            }
            else
            {
                _gainDb += (0 - _gainDb) * _o.IdleReturnPerFrame;
            }
        }
        else
        {
            _gainDb = 0;
        }

        // 5. Apply combined gain (linearly ramped across the frame to avoid clicks) and soft-limit
        double startTotalDb = mode == MicNoiseReductionMode.Off ? _prevTotalGainDb : _prevTotalGainDb;
        double endTotalDb = _gainDb + _expanderGainDb;
        _prevTotalGainDb = endTotalDb;

        double g0 = Math.Pow(10.0, startTotalDb / 20.0);
        double g1 = Math.Pow(10.0, endTotalDb / 20.0);
        double ceiling = _o.LimiterCeiling * 32767.0;
        double knee = ceiling * _o.LimiterKnee;
        double room = ceiling - knee;

        for (int i = 0; i < n; i++)
        {
            double g = g0 + (g1 - g0) * (i + 1) / n;
            double v = _work[i] * g;
            double a = Math.Abs(v);
            if (a > knee && room > 0)
                a = knee + room * Math.Tanh((a - knee) / room);
            frame[i] = (short)Math.Clamp(Math.Round(Math.Sign(v) * a), short.MinValue, short.MaxValue);
        }
    }

    private void ResetNoiseState()
    {
        _lx1 = _lx2 = _ly1 = _ly2 = 0;
        _expanderGainDb = 0;
        _prevTotalGainDb = _gainDb;
        _noiseFloorDb = -60.0;
        _noiseFloorSeeded = false;
        _subMinCur = -20.0;
        _subMinPrev = -20.0;
        _subFrameCount = 0;
        _holdFrames = 0;
        _voiceProbability = 0;
        _denoiser?.Reset();
    }

    private void UpdateNoiseFloorStandard(int n, double rmsDb)
    {
        if (rmsDb <= -120.0) return;

        // 2-tap linear prediction residual ratio distinguishes broadband cabin noise (>0.32) from voiced speech (<0.20).
        double predErrRatio = 1.0;
        if (n >= 4)
        {
            double r0 = 0, r1 = 0, r2 = 0;
            for (int i = 2; i < n; i++)
            {
                double x0 = _work[i];
                double x1 = _work[i - 1];
                double x2 = _work[i - 2];
                r0 += x0 * x0;
                r1 += x0 * x1;
                r2 += x0 * x2;
            }
            if (r0 > 1e-3)
            {
                double denom = r0 * r0 - r1 * r1 + 1e-6;
                double a1 = (r1 * r0 - r2 * r1) / denom;
                double a2 = (r0 * r2 - r1 * r1) / denom;
                double err = 0;
                for (int i = 2; i < n; i++)
                {
                    double e = _work[i] - a1 * _work[i - 1] - a2 * _work[i - 2];
                    err += e * e;
                }
                predErrRatio = Math.Clamp(err / r0, 0.0, 1.0);
            }
        }

        if (rmsDb < _subMinCur) _subMinCur = rmsDb;
        if (++_subFrameCount >= SubwindowFrames)
        {
            _subFrameCount = 0;
            _subMinPrev = _subMinCur;
            _subMinCur = rmsDb;
        }
        double slidingMin = Math.Clamp(Math.Min(_subMinCur, _subMinPrev), -65.0, -20.0);

        if (!_noiseFloorSeeded)
        {
            _noiseFloorDb = Math.Clamp(rmsDb, -65.0, -20.0);
            _noiseFloorSeeded = true;
            return;
        }

        if (rmsDb < _noiseFloorDb)
        {
            _noiseFloorDb += 0.25 * (rmsDb - _noiseFloorDb);
        }
        else if (predErrRatio > 0.32 || rmsDb <= slidingMin + 2.5)
        {
            double clamped = Math.Min(rmsDb, -20.0);
            _noiseFloorDb += 0.04 * (clamped - _noiseFloorDb);
        }

        _noiseFloorDb = Math.Clamp(_noiseFloorDb, -65.0, -20.0);
    }

    private static double RmsDbFs(ReadOnlySpan<float> samples)
    {
        double sumSq = 0;
        foreach (float v in samples) sumSq += (double)v * v;
        return DbFs(Math.Sqrt(sumSq / samples.Length));
    }

    private static double DbFs(double rms) => rms <= 1e-9 ? -200 : 20 * Math.Log10(rms / 32768.0);

    private readonly record struct BiquadCoeffs(double B0, double B1, double B2, double A1, double A2);

    private static BiquadCoeffs CreateHighPass(double cutoffHz)
    {
        double w0 = 2 * Math.PI * cutoffHz / AudioFormat.SampleRate;
        double cos = Math.Cos(w0);
        double alpha = Math.Sin(w0) / (2 * 0.70710678118654752);
        double a0 = 1 + alpha;
        return new BiquadCoeffs(
            (1 + cos) / 2 / a0,
            -(1 + cos) / a0,
            (1 + cos) / 2 / a0,
            -2 * cos / a0,
            (1 - alpha) / a0);
    }

    private static BiquadCoeffs CreateLowPass(double cutoffHz)
    {
        double w0 = 2 * Math.PI * cutoffHz / AudioFormat.SampleRate;
        double cos = Math.Cos(w0);
        double alpha = Math.Sin(w0) / (2 * 0.70710678118654752);
        double a0 = 1 + alpha;
        return new BiquadCoeffs(
            (1 - cos) / 2 / a0,
            (1 - cos) / a0,
            (1 - cos) / 2 / a0,
            -2 * cos / a0,
            (1 - alpha) / a0);
    }
}

/// <summary>Tuning for <see cref="MicProcessor"/>. Defaults suit speech into an FM node link.</summary>
public sealed record MicProcessorOptions
{
    public bool HighPass { get; init; } = true;
    public double HighPassHz { get; init; } = 300;

    public bool AutoGain { get; init; } = true;

    public MicNoiseReductionMode NoiseReduction { get; init; } = MicNoiseReductionMode.Off;

    /// <summary>Speech level the AGC aims for (RMS, dBFS). -21 dBFS RMS is roughly -6 dBFS peaks for speech.</summary>
    public double TargetRmsDbfs { get; init; } = -21;

    /// <summary>Frames quieter than this are treated as pauses and do not raise the gain.</summary>
    public double GateDbfs { get; init; } = -50;

    public double MaxGainDb { get; init; } = 24;
    public double MinGainDb { get; init; } = -12;

    /// <summary>Fraction of the gap closed per 20 ms frame when the gain must fall (~40 ms).</summary>
    public double AttackPerFrame { get; init; } = 0.5;

    /// <summary>Fraction of the gap closed per 20 ms frame when the gain may rise (~0.7 s).</summary>
    public double ReleasePerFrame { get; init; } = 0.03;

    /// <summary>Fraction of the way back to 0 dB per 20 ms frame while only noise is present (~1 s).</summary>
    public double IdleReturnPerFrame { get; init; } = 0.02;

    /// <summary>Output never exceeds this fraction of full scale (0.89 is about -1 dBFS).</summary>
    public double LimiterCeiling { get; init; } = 0.89;

    /// <summary>The soft limiter starts bending the signal above this fraction of the ceiling.</summary>
    public double LimiterKnee { get; init; } = 0.7;
}
