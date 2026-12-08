namespace NodeX.Core.Audio;

/// <summary>Where an <see cref="EchoTest"/> is.</summary>
public enum EchoTestState
{
    Idle,
    /// <summary>Microphone open, waiting for the user to start talking.</summary>
    Listening,
    /// <summary>Speech heard; recording until the user stops talking.</summary>
    Recording,
    /// <summary>Playing the recording back on this device.</summary>
    PlayingBack
}

/// <summary>
/// The transmit-side audio settings to imitate, so the echo sounds the way the node would hear this user. Settings can
/// pass its not-yet-saved values, so a change can be tried before saving.
/// </summary>
public sealed record EchoTestSettings(
    float MicGain = 1.0f,
    bool MicProcessing = true,
    bool TxAutoLevel = true,
    MicNoiseReductionMode NoiseReduction = MicNoiseReductionMode.Standard,
    float RxGain = 1.0f,
    bool RxAutoLevel = false);

/// <summary>
/// Decides from per-20 ms levels when someone starts and stops talking. Pure and clock-free, so it can be tested.
/// The noise floor is learned from the quiet before speech; speech starts after <see cref="StartFrames"/> loud frames
/// in a row and ends after <see cref="EndSilenceFrames"/> quiet ones (with a lower "still talking" threshold, so a
/// soft word mid-sentence does not end it).
/// </summary>
public sealed class EchoSpeechDetector
{
    public const int WarmUpFrames = 10;          // 200 ms: device start-up clicks are not speech
    public const int StartFrames = 4;            // 80 ms above the start threshold
    public const int EndSilenceFrames = 75;      // 1.5 s of quiet ends the recording
    public const double MinStartDbfs = -50;      // never trigger on a near-silent signal
    public const double StartAboveFloorDb = 12;
    public const double KeepAboveFloorDb = 8;
    public const double FloorRiseDbPerFrame = 0.05;   // 2.5 dB/s: the floor follows a slowly rising room noise

    private int _frames;
    private int _loudRun;
    private int _quietRun;
    private double _floor = double.NaN;

    public bool InSpeech { get; private set; }

    /// <summary>Frames since speech started that were above the "still talking" threshold, the last one included.</summary>
    public int FramesSinceLastVoice => InSpeech ? _quietRun : 0;

    public double NoiseFloorDbfs => double.IsNaN(_floor) ? -96 : _floor;

    public void Reset()
    {
        _frames = 0;
        _loudRun = 0;
        _quietRun = 0;
        _floor = double.NaN;
        InSpeech = false;
    }

    public enum Result { None, SpeechStarted, SpeechEnded }

    public Result Step(double levelDbfs)
    {
        if (!double.IsFinite(levelDbfs)) levelDbfs = -96;
        _frames++;

        if (!InSpeech)
        {
            if (double.IsNaN(_floor) || levelDbfs < _floor) _floor = levelDbfs;
            else if (_loudRun == 0) _floor = Math.Min(levelDbfs, _floor + FloorRiseDbPerFrame);

            if (_frames <= WarmUpFrames) return Result.None;

            double start = Math.Max(_floor + StartAboveFloorDb, MinStartDbfs);
            if (levelDbfs >= start)
            {
                if (++_loudRun >= StartFrames)
                {
                    InSpeech = true;
                    _quietRun = 0;
                    return Result.SpeechStarted;
                }
            }
            else
            {
                _loudRun = 0;
            }
            return Result.None;
        }

        double keep = Math.Max(_floor + KeepAboveFloorDb, MinStartDbfs - 4);
        if (levelDbfs >= keep) _quietRun = 0;
        else if (++_quietRun >= EndSilenceFrames) return Result.SpeechEnded;
        return Result.None;
    }

    /// <summary>RMS level of a frame in dBFS (-96 for silence).</summary>
    public static double LevelDbfs(ReadOnlySpan<short> frame)
    {
        if (frame.IsEmpty) return -96;
        double sum = 0;
        foreach (short s in frame) sum += (double)s * s;
        double rms = Math.Sqrt(sum / frame.Length);
        return rms < 1 ? -96 : Math.Max(-96, 20 * Math.Log10(rms / 32768.0));
    }
}

/// <summary>
/// Built-in echo test: records the user from the microphone and plays it back on this device when they stop
/// talking. <b>Strictly local.</b> It is given only a factory for audio devices: it has no link, session, voice
/// channel or PTT controller, so nothing it captures can reach a node. It opens its own microphone, so it stops
/// itself the moment anything is about to transmit (<see cref="CancelForTransmit"/>, wired to
/// <see cref="TransmitPolicy.KeyStarting"/>) and the link gets the microphone; and it will not start while a link
/// is keyed. The recording goes through the same microphone gain, clean-up, noise reduction and µ-law coding as
/// a transmission, so the echo is what the node would hear. Nothing is saved to disk.
/// </summary>
public sealed class EchoTest : IAsyncDisposable
{
    public static readonly TimeSpan MaxWaitForSpeech = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan MaxRecording = TimeSpan.FromSeconds(30);
    public const int PreRollFrames = 15;     // 300 ms kept from just before speech was detected
    public const int TailFrames = 15;        // 300 ms kept after the last word

    private readonly Func<IAudioDeviceService> _audioFactory;
    private readonly Func<bool>? _isTransmitting;
    private readonly Lock _gate = new();

    private IAudioDeviceService? _device;
    private CancellationTokenSource? _cts;
    private Task? _run;
    private int _generation;

    // Capture-thread state (guarded by _gate).
    private PcmFramer? _framer;
    private MicProcessor? _processor;
    private EchoTestSettings _settings = new();
    private readonly EchoSpeechDetector _detector = new();
    private readonly Queue<short[]> _preRoll = new();
    private List<short[]>? _recorded;
    private TaskCompletionSource<string?>? _captureDone;
    private int _framesSeen;

    /// <param name="audioFactory">Creates a fresh local audio device (the same factory links use).</param>
    /// <param name="isTransmitting">True while any link is keyed; the test will not start then.</param>
    public EchoTest(Func<IAudioDeviceService> audioFactory, Func<bool>? isTransmitting = null)
    {
        _audioFactory = audioFactory ?? throw new ArgumentNullException(nameof(audioFactory));
        _isTransmitting = isTransmitting;
    }

    public EchoTestState State { get; private set; }

    /// <summary>Why the last test ended other than normally ("" after a normal playback).</summary>
    public string LastMessage { get; private set; } = "";

    /// <summary>Length of the last recording played back.</summary>
    public TimeSpan LastRecordingLength { get; private set; }

    /// <summary>Smoothed microphone level while listening/recording, 0..1.</summary>
    public double InputLevel { get; private set; }

    /// <summary>Raised (on any thread) when <see cref="State"/>, <see cref="LastMessage"/> or <see cref="InputLevel"/> change.</summary>
    public event Action? StateChanged;

    public bool IsRunning => State != EchoTestState.Idle;

    /// <summary>
    /// Starts listening. Returns false (with <see cref="LastMessage"/> set) if it cannot start: already running,
    /// or a link is transmitting.
    /// </summary>
    public bool Start(EchoTestSettings? settings = null)
    {
        lock (_gate)
        {
            if (State != EchoTestState.Idle) return false;
            if (_isTransmitting?.Invoke() == true)
            {
                LastMessage = "Can't test while transmitting. Release PTT first.";
                RaiseChanged();
                return false;
            }

            _settings = settings ?? new EchoTestSettings();
            var nr = MicNoiseReductionPolicy.Sanitize(_settings.NoiseReduction);
            _processor = new MicProcessor(new MicProcessorOptions
            {
                HighPass = _settings.MicProcessing,
                AutoGain = _settings.MicProcessing && _settings.TxAutoLevel,
                NoiseReduction = nr
            });
            _framer = new PcmFramer();
            _detector.Reset();
            _preRoll.Clear();
            _recorded = null;
            _framesSeen = 0;
            InputLevel = 0;
            LastMessage = "";
            _captureDone = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);

            var cts = new CancellationTokenSource();
            _cts = cts;
            int generation = ++_generation;
            State = EchoTestState.Listening;
            _run = Task.Run(() => RunAsync(generation, cts.Token));
        }
        RaiseChanged();
        return true;
    }

    /// <summary>Stops whatever the test is doing. Nothing is played after this.</summary>
    public Task StopAsync() => StopCoreAsync("");

    /// <summary>
    /// Called just before any link keys up: closes the test's microphone at once (synchronously) so the link can open
    /// it, then finishes stopping in the background.
    /// </summary>
    public void CancelForTransmit()
    {
        if (State == EchoTestState.Idle) return;
        _ = StopCoreAsync("Echo test stopped because NodeX started transmitting.");
    }

    private async Task StopCoreAsync(string message)
    {
        CancellationTokenSource? cts;
        Task? run;
        IAudioDeviceService? device;
        lock (_gate)
        {
            if (State == EchoTestState.Idle) return;
            cts = _cts;
            run = _run;
            device = _device;
            _cts = null;
            _run = null;
            _generation++;
            _captureDone?.TrySetResult(null);
            State = EchoTestState.Idle;
            InputLevel = 0;
            LastMessage = message;
        }
        // Outside the lock: a driver's StopCapture can wait for its capture thread, which may be waiting for the lock.
        StopCapture(device);
        cts?.Cancel();
        RaiseChanged();
        if (run != null)
        {
            try { await run.ConfigureAwait(false); } catch (Exception) { }
        }
        cts?.Dispose();
    }

    private static void StopCapture(IAudioDeviceService? device)
    {
        if (device != null && device.IsCapturing)
        {
            try { device.StopCapture(); } catch (Exception) { }
        }
    }

    private async Task RunAsync(int generation, CancellationToken ct)
    {
        IAudioDeviceService? device = null;
        string? endMessage = null;
        try
        {
            device = _audioFactory();
            lock (_gate)
            {
                if (generation != _generation) return;
                _device = device;
                device.StartCapture(OnCaptureBlock);
            }

            Task<string?> captured = _captureDone!.Task;
            var waitAll = Task.Delay(MaxWaitForSpeech + MaxRecording + TimeSpan.FromSeconds(5), ct);
            if (await Task.WhenAny(captured, waitAll).ConfigureAwait(false) != captured) return;
            string? captureMessage = await captured.ConfigureAwait(false);

            short[] clip;
            lock (_gate)
            {
                if (generation != _generation) return;
                clip = TakeRecordingLocked();
                InputLevel = 0;
            }
            StopCapture(device);   // the microphone is closed before anything is played: no feedback loop
            if (captureMessage != null || clip.Length == 0)
            {
                endMessage = captureMessage ?? "Didn't hear anything. Check the microphone and try again.";
                return;
            }
            lock (_gate)
            {
                if (generation != _generation) return;
                LastRecordingLength = AudioFormat.SamplesToDuration(clip.Length);
                State = EchoTestState.PlayingBack;
            }
            RaiseChanged();

            await PlayAsync(device, clip, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            endMessage = $"Echo test could not use the audio device: {ex.Message}";
        }
        finally
        {
            bool changed = false;
            lock (_gate)
            {
                if (ReferenceEquals(_device, device)) _device = null;
                if (generation == _generation && State != EchoTestState.Idle)
                {
                    State = EchoTestState.Idle;
                    InputLevel = 0;
                    LastMessage = endMessage ?? "";
                    _cts = null;
                    _run = null;
                    changed = true;
                }
            }
            if (device != null)
            {
                try { if (device.IsCapturing) device.StopCapture(); } catch (Exception) { }
                try { device.StopPlayback(); } catch (Exception) { }
                try { await device.DisposeAsync().ConfigureAwait(false); } catch (Exception) { }
            }
            if (changed) RaiseChanged();
        }
    }

    private async Task PlayAsync(IAudioDeviceService device, short[] clip, CancellationToken ct)
    {
        device.StartPlayback();
        var rx = new RxAudioProcessor { Gain = _settings.RxGain, AutoLevel = _settings.RxAutoLevel };
        short[] frame = new short[AudioFormat.SamplesPerFrame];
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(AudioFormat.FrameMilliseconds));
        for (int offset = 0; offset < clip.Length && !ct.IsCancellationRequested; offset += frame.Length)
        {
            int count = Math.Min(frame.Length, clip.Length - offset);
            clip.AsSpan(offset, count).CopyTo(frame);
            rx.Process(frame.AsSpan(0, count));
            device.EnqueuePlaybackPcm(frame.AsMemory(0, count));
            await timer.WaitForNextTickAsync(ct).ConfigureAwait(false);
        }
        int tailMs = (int)Math.Clamp(device.BufferedPlayback.TotalMilliseconds + 80, 80, 400);
        await Task.Delay(tailMs, ct).ConfigureAwait(false);
    }

    // ----- capture thread -----

    private void OnCaptureBlock(ReadOnlyMemory<short> block)
    {
        bool raise = false;
        lock (_gate)
        {
            if (_framer == null || _captureDone == null || _captureDone.Task.IsCompleted) return;
            if (State is not (EchoTestState.Listening or EchoTestState.Recording)) return;
            _framer.Push(block.Span, frame => raise |= OnFrameLocked(frame));
        }
        if (raise) RaiseChanged();
    }

    /// <summary>Returns true when something the UI shows changed.</summary>
    private bool OnFrameLocked(ReadOnlySpan<short> frame)
    {
        if (_captureDone!.Task.IsCompleted) return false;
        _framesSeen++;

        short[] processed = new short[frame.Length];
        float gain = NodeAudioEngine.SanitizeMicGain(_settings.MicGain);
        for (int i = 0; i < frame.Length; i++)
            processed[i] = (short)Math.Clamp(frame[i] * gain, short.MinValue, short.MaxValue);

        double level = EchoSpeechDetector.LevelDbfs(processed);
        var step = _detector.Step(level);

        if (_settings.MicProcessing || _settings.NoiseReduction != MicNoiseReductionMode.Off)
            _processor!.Process(processed);
        RoundTripUlaw(processed);

        double shown = Math.Clamp((level + 60) / 60, 0, 1);
        bool changed = Math.Abs(shown - InputLevel) > 0.02;
        InputLevel = InputLevel * 0.6 + shown * 0.4;

        if (State == EchoTestState.Listening)
        {
            _preRoll.Enqueue(processed);
            while (_preRoll.Count > PreRollFrames) _preRoll.Dequeue();

            if (step == EchoSpeechDetector.Result.SpeechStarted)
            {
                _recorded = [.. _preRoll];
                _preRoll.Clear();
                State = EchoTestState.Recording;
                return true;
            }
            if (_framesSeen * AudioFormat.FrameMilliseconds >= MaxWaitForSpeech.TotalMilliseconds)
            {
                _captureDone.TrySetResult("Didn't hear anything. Check the microphone and try again.");
                return true;
            }
            return changed;
        }

        _recorded!.Add(processed);
        int recordedMs = _recorded.Count * AudioFormat.FrameMilliseconds;
        if (step == EchoSpeechDetector.Result.SpeechEnded || recordedMs >= MaxRecording.TotalMilliseconds)
        {
            // Keep a short tail after the last word; drop the rest of the trailing silence.
            int drop = Math.Max(0, _detector.FramesSinceLastVoice - TailFrames);
            if (drop > 0 && drop < _recorded.Count) _recorded.RemoveRange(_recorded.Count - drop, drop);
            _captureDone.TrySetResult(null);
            return true;
        }
        return changed;
    }

    private short[] TakeRecordingLocked()
    {
        var frames = _recorded;
        _recorded = null;
        if (frames == null || frames.Count == 0) return [];
        var all = new short[frames.Sum(f => f.Length)];
        int at = 0;
        foreach (var f in frames)
        {
            f.CopyTo(all, at);
            at += f.Length;
        }
        return all;
    }

    /// <summary>Encodes and decodes through G.711 µ-law, as a transmission does, so the echo has the node's sound.</summary>
    private static void RoundTripUlaw(Span<short> pcm)
    {
        Span<byte> ulaw = stackalloc byte[pcm.Length];
        G711Ulaw.Encode(pcm, ulaw);
        G711Ulaw.Decode(ulaw, pcm);
    }

    private void RaiseChanged()
    {
        try { StateChanged?.Invoke(); } catch (Exception) { }
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);
}
