using NodeX.Core.Audio;
using NodeX.Core.Settings;

namespace NodeX.Core.Tests;

/// <summary>
/// Guard for "I can key but nobody hears me" (owner report after 1.38, from Android Auto). These run the whole
/// transmit path (key, microphone opens, processing, G.711, send) and fail if what reaches the link is close to
/// silence. Whatever is added to the microphone path later must keep them passing; see PROJECT_SPEC.md §4.4.
/// </summary>
public class TransmitAudioRegressionTests
{
    private sealed class KeyedChannel : IVoiceChannel
    {
        private bool _tx;
        public bool IsTransmitting { get => _tx; set { _tx = value; TransmittingChanged?.Invoke(value); } }
        public event Action<bool>? TransmittingChanged;
        public List<byte[]> Sent { get; } = [];
        public event Action<ushort, ReadOnlyMemory<byte>>? VoiceFrameReceived { add { } remove { } }
        public bool HasSubscribers => false;

        public Task SendAudioFrameAsync(ReadOnlyMemory<byte> ulawAudio, CancellationToken cancellationToken = default)
        {
            lock (Sent) Sent.Add(ulawAudio.ToArray());
            return Task.CompletedTask;
        }
    }

    private sealed class Mic : IAudioDeviceService
    {
        public Action<ReadOnlyMemory<short>>? Capture;
        public bool IsCapturing { get; private set; }
        public bool IsPlaying { get; private set; }
        public TimeSpan BufferedPlayback => TimeSpan.Zero;
        public event Action<string>? ErrorOccurred { add { } remove { } }
        public void StartCapture(Action<ReadOnlyMemory<short>> onPcm) { Capture = onPcm; IsCapturing = true; }
        public void StopCapture() => IsCapturing = false;
        public void StartPlayback() => IsPlaying = true;
        public void StopPlayback() => IsPlaying = false;
        public void EnqueuePlaybackPcm(ReadOnlyMemory<short> pcm) { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Theory]
    [InlineData(MicNoiseReductionMode.Off, 600)]       // a normal voice
    [InlineData(MicNoiseReductionMode.Standard, 600)]
    [InlineData(MicNoiseReductionMode.Strong, 600)]
    [InlineData(MicNoiseReductionMode.Off, 150)]       // 12 dB quieter, as from a distant car microphone
    [InlineData(MicNoiseReductionMode.Standard, 150)]
    [InlineData(MicNoiseReductionMode.Strong, 150)]
    public async Task KeyingWithAVoiceAlreadyPresent_PutsAudibleAudioOnTheLink(MicNoiseReductionMode mode, int level)
    {
        var channel = new KeyedChannel();
        var mic = new Mic();
        await using var engine = new NodeAudioEngine(channel, mic,
            new NodeAudioEngineOptions { OpenMicOnlyWhileKeyed = true, MicProcessing = true })
        {
            MicNoiseReduction = mode
        };
        engine.Start();
        channel.IsTransmitting = true;
        Assert.True(mic.IsCapturing, "keying did not open the microphone");

        // Three seconds of speech-like syllables (changing pitch, short gaps), talking from the very first sample.
        double[] pitches = [120, 150, 175, 135, 160];
        var voiced = new List<int>();
        double phase = 0;
        for (int f = 0; f < 150; f++)
        {
            int syllable = f / 13, within = f % 13;       // 180 ms of voice, 80 ms of gap
            bool speaking = within < 9;
            if (speaking) voiced.Add(f);
            var frame = new short[160];
            for (int i = 0; i < 160; i++)
            {
                phase += 2 * Math.PI * pitches[syllable % pitches.Length] * (1 + 0.1 * within / 9.0) / 8000.0;
                if (!speaking) continue;
                double v = 0;
                for (int h = 3; h <= 14; h++) v += Math.Sin(h * phase) / (1 + Math.Abs(h - 5) * 0.5);
                frame[i] = (short)Math.Round(v * level);
            }
            mic.Capture!(frame);

            // Paced, so the bounded send queue never drops a frame.
            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                lock (channel.Sent) if (channel.Sent.Count > f) break;
                Assert.True(waited.Elapsed < TimeSpan.FromSeconds(15), $"frame {f} was never sent");
                await Task.Delay(1);
            }
        }

        double sumSquares = 0;
        int samples = 0;
        lock (channel.Sent)
            foreach (int f in voiced)
                foreach (short s in G711Ulaw.Decode(channel.Sent[f])) { sumSquares += (double)s * s; samples++; }
        double dbfs = 20 * Math.Log10(Math.Max(1e-9, Math.Sqrt(sumSquares / samples)) / 32768.0);

        Assert.True(dbfs > -38.0, $"{mode}: the link received {dbfs:F1} dBFS of voice (input level {level})");
    }

    [Fact]
    public void DefaultSettings_DoNotSwitchToStrongInTheCar()
    {
        var s = new NodeSettings();
        Assert.False(s.StrongNoiseReductionInCar);
        Assert.Equal(MicNoiseReductionMode.Standard,
            MicNoiseReductionPolicy.ResolveEffective(s.MicNoiseReduction, inCar: true, s.StrongNoiseReductionInCar));
    }
}
