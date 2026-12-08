using System.Reflection;
using NodeX.Core.Audio;

namespace NodeX.Core.Tests;

public class EchoSpeechDetectorTests
{
    private const double Quiet = -70, Loud = -20;

    private static EchoSpeechDetector.Result Feed(EchoSpeechDetector d, double level, int frames)
    {
        var last = EchoSpeechDetector.Result.None;
        for (int i = 0; i < frames; i++)
        {
            var r = d.Step(level);
            if (r != EchoSpeechDetector.Result.None) last = r;
        }
        return last;
    }

    [Fact]
    public void Silence_NeverStartsSpeech()
    {
        var d = new EchoSpeechDetector();
        Assert.Equal(EchoSpeechDetector.Result.None, Feed(d, Quiet, 500));
        Assert.False(d.InSpeech);
    }

    [Fact]
    public void Speech_StartsAfterAFewLoudFrames_AndEndsAfterQuiet()
    {
        var d = new EchoSpeechDetector();
        Feed(d, Quiet, 20);
        Assert.Equal(EchoSpeechDetector.Result.None, Feed(d, Loud, EchoSpeechDetector.StartFrames - 1));
        Assert.Equal(EchoSpeechDetector.Result.SpeechStarted, d.Step(Loud));

        Feed(d, Loud, 30);
        Assert.Equal(EchoSpeechDetector.Result.None, Feed(d, Quiet, EchoSpeechDetector.EndSilenceFrames - 1));
        Assert.Equal(EchoSpeechDetector.Result.SpeechEnded, d.Step(Quiet));
    }

    [Fact]
    public void AShortPauseMidSentence_DoesNotEndSpeech()
    {
        var d = new EchoSpeechDetector();
        Feed(d, Quiet, 20);
        Feed(d, Loud, 10);
        Assert.Equal(EchoSpeechDetector.Result.None, Feed(d, Quiet, 40));   // 0.8 s breath
        Assert.Equal(EchoSpeechDetector.Result.None, Feed(d, Loud, 10));
        Assert.True(d.InSpeech);
    }

    [Fact]
    public void AClickDuringWarmUp_IsNotSpeech()
    {
        var d = new EchoSpeechDetector();
        Assert.Equal(EchoSpeechDetector.Result.None, Feed(d, Loud, EchoSpeechDetector.WarmUpFrames));
        Assert.False(d.InSpeech);
    }

    [Fact]
    public void LevelDbfs_IsSane()
    {
        Assert.Equal(-96, EchoSpeechDetector.LevelDbfs(new short[160]));
        short[] full = Enumerable.Repeat(short.MaxValue, 160).ToArray();
        Assert.InRange(EchoSpeechDetector.LevelDbfs(full), -0.1, 0.0);
    }
}

public class EchoTestTests
{
    /// <summary>Records every call; capture blocks are pushed by the test on its own thread.</summary>
    private sealed class FakeDevice : IAudioDeviceService
    {
        private Action<ReadOnlyMemory<short>>? _onPcm;
        public readonly List<short> Played = [];
        public bool CapturingWhenPlaybackStarted;
        public int StartCaptureCalls;

        public bool IsCapturing { get; private set; }
        public bool IsPlaying { get; private set; }
        public TimeSpan BufferedPlayback => TimeSpan.Zero;
        public event Action<string>? ErrorOccurred { add { } remove { } }

        public void StartCapture(Action<ReadOnlyMemory<short>> onPcmSampleBlock)
        {
            StartCaptureCalls++;
            _onPcm = onPcmSampleBlock;
            IsCapturing = true;
        }

        public void StopCapture()
        {
            IsCapturing = false;
            _onPcm = null;
        }

        public void StartPlayback()
        {
            CapturingWhenPlaybackStarted = IsCapturing;
            IsPlaying = true;
        }

        public void StopPlayback() => IsPlaying = false;

        public void EnqueuePlaybackPcm(ReadOnlyMemory<short> pcm)
        {
            lock (Played) Played.AddRange(pcm.ToArray());
        }

        public void Push(short amplitude, int milliseconds)
        {
            var rnd = new Random(1);
            int frames = milliseconds / AudioFormat.FrameMilliseconds;
            for (int f = 0; f < frames; f++)
            {
                var block = new short[AudioFormat.SamplesPerFrame];
                for (int i = 0; i < block.Length; i++)
                    block[i] = amplitude == 0 ? (short)rnd.Next(-3, 4)
                        : (short)(amplitude * Math.Sin(2 * Math.PI * 440 * (f * block.Length + i) / AudioFormat.SampleRate));
                _onPcm?.Invoke(block);
            }
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static async Task WaitUntil(Func<bool> condition, int timeoutMs = 5000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException();
            await Task.Delay(10);
        }
    }

    private static EchoTestSettings Plain => new(MicProcessing: false, NoiseReduction: MicNoiseReductionMode.Off);

    [Fact]
    public async Task TalkThenStop_PlaysTheRecordingBack_WithTheMicClosedFirst()
    {
        var dev = new FakeDevice();
        await using var echo = new EchoTest(() => dev);

        Assert.True(echo.Start(Plain));
        await WaitUntil(() => dev.IsCapturing);

        dev.Push(0, 400);                     // room
        Assert.Equal(EchoTestState.Listening, echo.State);
        dev.Push(8000, 600);                  // speech
        Assert.Equal(EchoTestState.Recording, echo.State);
        dev.Push(0, 1600);                    // stopped talking

        await WaitUntil(() => echo.State == EchoTestState.Idle);
        Assert.False(dev.CapturingWhenPlaybackStarted);   // never plays into an open mic
        Assert.Equal("", echo.LastMessage);

        // pre-roll + speech + short tail; the rest of the trailing silence is dropped
        double playedMs = dev.Played.Count * 1000.0 / AudioFormat.SampleRate;
        Assert.InRange(playedMs, 600, 1400);
        Assert.InRange(echo.LastRecordingLength.TotalMilliseconds, 600, 1400);
    }

    [Fact]
    public async Task NoSpeech_EndsWithAMessage_AndPlaysNothing()
    {
        var dev = new FakeDevice();
        await using var echo = new EchoTest(() => dev);
        echo.Start(Plain);
        await WaitUntil(() => dev.IsCapturing);

        dev.Push(0, (int)EchoTest.MaxWaitForSpeech.TotalMilliseconds + 100);

        await WaitUntil(() => echo.State == EchoTestState.Idle);
        Assert.Contains("Didn't hear anything", echo.LastMessage);
        Assert.Empty(dev.Played);
        Assert.False(dev.IsCapturing);
    }

    [Fact]
    public async Task KeyStarting_ClosesTheEchoMicrophoneAtOnce_AndPlaysNothing()
    {
        var dev = new FakeDevice();
        var policy = new TransmitPolicy();
        await using var echo = new EchoTest(() => dev);
        policy.KeyStarting += echo.CancelForTransmit;

        echo.Start(Plain);
        await WaitUntil(() => dev.IsCapturing);
        dev.Push(0, 400);
        dev.Push(8000, 400);
        Assert.Equal(EchoTestState.Recording, echo.State);

        policy.NotifyKeyStarting();

        Assert.False(dev.IsCapturing);            // synchronously: the link can open the mic straight after
        Assert.Equal(EchoTestState.Idle, echo.State);
        Assert.Contains("transmitting", echo.LastMessage);
        dev.Push(0, 2000);
        await Task.Delay(100);
        Assert.Empty(dev.Played);
    }

    [Fact]
    public async Task RealPttKey_StopsARunningEchoTest()
    {
        var dev = new FakeDevice();
        var policy = new TransmitPolicy();
        await using var echo = new EchoTest(() => dev);
        policy.KeyStarting += echo.CancelForTransmit;
        echo.Start(Plain);
        await WaitUntil(() => dev.IsCapturing);

        using var s = new Iax2Session { LocalNodeNumber = "1234", RemoteNodeNumber = "2000" };
        s.SetStateForTests(Iax2SessionState.Connected);
        using var ptt = new NodePttController(s) { Policy = policy };
        await ptt.HandleButtonAsync(true, PttSource.MediaKey);

        Assert.True(ptt.IsPttActive);
        Assert.False(dev.IsCapturing);
        Assert.Equal(EchoTestState.Idle, echo.State);
    }

    [Fact]
    public void Start_IsRefused_WhileTransmitting()
    {
        var dev = new FakeDevice();
        var echo = new EchoTest(() => dev, isTransmitting: () => true);

        Assert.False(echo.Start(Plain));
        Assert.Equal(EchoTestState.Idle, echo.State);
        Assert.Equal(0, dev.StartCaptureCalls);
        Assert.Contains("transmitting", echo.LastMessage);
    }

    [Fact]
    public async Task Stop_WhileListening_ClosesTheMic()
    {
        var dev = new FakeDevice();
        await using var echo = new EchoTest(() => dev);
        echo.Start(Plain);
        await WaitUntil(() => dev.IsCapturing);

        await echo.StopAsync();

        Assert.False(dev.IsCapturing);
        Assert.Equal(EchoTestState.Idle, echo.State);
        Assert.Equal("", echo.LastMessage);
    }

    [Fact]
    public void NotifyKeyStarting_SurvivesAThrowingHandler()
    {
        var policy = new TransmitPolicy();
        bool second = false;
        policy.KeyStarting += () => throw new InvalidOperationException();
        policy.KeyStarting += () => second = true;

        policy.NotifyKeyStarting();
        Assert.True(second);
    }

    /// <summary>
    /// Guard for "strictly local": the echo test must hold nothing that can carry audio to a node. If a future change
    /// gives it a session, link, voice channel or PTT controller, this fails.
    /// </summary>
    [Fact]
    public void EchoTest_HasNoPathToTheNetwork()
    {
        Type[] forbidden =
        [
            typeof(Iax2Session), typeof(NodePttController), typeof(IVoiceChannel), typeof(NodeAudioEngine),
            typeof(NodeLink), typeof(NodeRuntime)
        ];
        var fields = typeof(EchoTest).GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        foreach (var f in fields)
            Assert.DoesNotContain(forbidden, t => t.IsAssignableFrom(f.FieldType));

        var ctorParams = typeof(EchoTest).GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType);
        foreach (var p in ctorParams)
            Assert.DoesNotContain(forbidden, t => t.IsAssignableFrom(p));
    }
}
