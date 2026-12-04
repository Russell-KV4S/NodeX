using System.Globalization;

namespace NodeX.Core.Audio;

/// <summary>What one transmission actually carried: the microphone as delivered, and what was sent.</summary>
public sealed record TransmitOverReport(
    TimeSpan Keyed,
    int Frames,
    double MicPeakDbfs,
    double MicRmsDbfs,
    double SentRmsDbfs)
{
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"keyed {Keyed.TotalSeconds:F1} s, {Frames} frames, mic peak {MicPeakDbfs:F0} dBFS, mic level {MicRmsDbfs:F0} dBFS, sent level {SentRmsDbfs:F0} dBFS");
}

/// <summary>
/// Measures each transmission so "I keyed but nobody heard me" can be answered from the log: no frames at all,
/// digital silence from the operating system, a very weak microphone, or audio that was fine when it left.
/// Thread-safe: frames arrive on the capture thread, keying on others.
/// </summary>
public sealed class TransmitMonitor
{
    /// <summary>A microphone whose loudest sample stays at or below this is delivering nothing (about -78 dBFS).</summary>
    public const int SilencePeak = 4;

    private readonly Lock _lock = new();
    private long _startedAt;
    private bool _keyed;
    private int _frames;
    private int _micPeak;
    private double _micSquares, _sentSquares;
    private long _samples;
    private int _generation;

    /// <summary>Starts measuring a transmission; returns a number identifying it.</summary>
    public int Begin()
    {
        lock (_lock)
        {
            _keyed = true;
            _startedAt = System.Diagnostics.Stopwatch.GetTimestamp();
            _frames = 0;
            _micPeak = 0;
            _micSquares = _sentSquares = 0;
            _samples = 0;
            return ++_generation;
        }
    }

    public void Add(ReadOnlySpan<short> microphone, ReadOnlySpan<short> sent)
    {
        lock (_lock)
        {
            if (!_keyed) return;
            _frames++;
            foreach (short s in microphone)
            {
                _micPeak = Math.Max(_micPeak, Math.Abs((int)s));
                _micSquares += (double)s * s;
            }
            foreach (short s in sent) _sentSquares += (double)s * s;
            _samples += microphone.Length;
        }
    }

    /// <summary>True while transmission <paramref name="generation"/> is still keyed and nothing audible has arrived.</summary>
    public bool IsStillSilent(int generation)
    {
        lock (_lock) return _keyed && generation == _generation && _micPeak <= SilencePeak;
    }

    /// <summary>Ends the transmission and reports it; null when none was being measured.</summary>
    public TransmitOverReport? End()
    {
        lock (_lock)
        {
            if (!_keyed) return null;
            _keyed = false;
            return new TransmitOverReport(
                System.Diagnostics.Stopwatch.GetElapsedTime(_startedAt),
                _frames,
                Db(_micPeak),
                Db(_samples == 0 ? 0 : Math.Sqrt(_micSquares / _samples)),
                Db(_samples == 0 ? 0 : Math.Sqrt(_sentSquares / _samples)));
        }
    }

    private static double Db(double value) => value <= 0 ? -120 : Math.Max(-120, 20 * Math.Log10(value / 32768.0));
}
