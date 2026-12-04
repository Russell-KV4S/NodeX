using NodeX.Core.Audio;
using NodeX.Core.Settings;
using NodeX.UI.ViewModels;

namespace NodeX.Core.Tests;

public class NoiseReductionTests
{
    private const int Frame = AudioFormat.SamplesPerFrame;

    private static double RmsDb(ReadOnlySpan<short> s)
    {
        double sum = 0;
        for (int i = 0; i < s.Length; i++) sum += (double)s[i] * s[i];
        return 20.0 * Math.Log10(Math.Max(1e-9, Math.Sqrt(sum / s.Length)) / 32768.0);
    }

    private static double RmsDb(ReadOnlySpan<float> s)
    {
        double sum = 0;
        for (int i = 0; i < s.Length; i++) sum += (double)s[i] * s[i];
        return 20.0 * Math.Log10(Math.Max(1e-9, Math.Sqrt(sum / s.Length)) / 32768.0);
    }

    private static float[] MakeNoiseFrame(Random rng, double rmsDbfs)
    {
        // Uniform random noise scaled to target RMS
        double amp = 32768.0 * Math.Pow(10.0, rmsDbfs / 20.0) * Math.Sqrt(3.0);
        var buf = new float[Frame];
        for (int i = 0; i < Frame; i++)
            buf[i] = (float)((rng.NextDouble() * 2.0 - 1.0) * amp);
        return buf;
    }

    private static short[] MakeNoiseShortFrame(Random rng, double rmsDbfs)
    {
        var f = MakeNoiseFrame(rng, rmsDbfs);
        var s = new short[Frame];
        for (int i = 0; i < Frame; i++)
            s[i] = (short)Math.Clamp(Math.Round(f[i]), short.MinValue, short.MaxValue);
        return s;
    }

    private static float[] MakeVoicedHarmonicsFrame(ref long sampleIndex, double rmsDbfs)
    {
        // Harmonic voice-like complex: 350 + 700 + 1050 + 1400 Hz
        double targetRms = 32768.0 * Math.Pow(10.0, rmsDbfs / 20.0);
        var buf = new float[Frame];
        double sumSq = 0;
        for (int i = 0; i < Frame; i++, sampleIndex++)
        {
            double t = (double)sampleIndex / AudioFormat.SampleRate;
            double v = 0.45 * Math.Sin(2 * Math.PI * 350 * t)
                     + 0.30 * Math.Sin(2 * Math.PI * 700 * t)
                     + 0.15 * Math.Sin(2 * Math.PI * 1050 * t)
                     + 0.10 * Math.Sin(2 * Math.PI * 1400 * t);
            buf[i] = (float)v;
            sumSq += v * v;
        }
        double scale = targetRms / Math.Max(1e-9, Math.Sqrt(sumSq / Frame));
        for (int i = 0; i < Frame; i++) buf[i] = (float)(buf[i] * scale);
        return buf;
    }

    // ----- 1. Policy Tests -----

    [Fact]
    public void Policy_Sanitize_HandlesInvalidValues()
    {
        Assert.Equal(MicNoiseReductionMode.Off, MicNoiseReductionPolicy.Sanitize(MicNoiseReductionMode.Off));
        Assert.Equal(MicNoiseReductionMode.Standard, MicNoiseReductionPolicy.Sanitize(MicNoiseReductionMode.Standard));
        Assert.Equal(MicNoiseReductionMode.Strong, MicNoiseReductionPolicy.Sanitize(MicNoiseReductionMode.Strong));
        Assert.Equal(MicNoiseReductionMode.Standard, MicNoiseReductionPolicy.Sanitize((MicNoiseReductionMode)99));
        Assert.Equal(MicNoiseReductionMode.Standard, MicNoiseReductionPolicy.Sanitize((MicNoiseReductionMode)(-1)));
    }

    [Fact]
    public void Policy_ResolveEffective_RespectsOff_AndUsesStrongInCarOnlyWhenChosen()
    {
        Assert.Equal(MicNoiseReductionMode.Off,
            MicNoiseReductionPolicy.ResolveEffective(MicNoiseReductionMode.Off, inCar: true, strongInCar: true));
        Assert.Equal(MicNoiseReductionMode.Strong,
            MicNoiseReductionPolicy.ResolveEffective(MicNoiseReductionMode.Standard, inCar: true, strongInCar: true));
        Assert.Equal(MicNoiseReductionMode.Off,
            MicNoiseReductionPolicy.ResolveEffective(MicNoiseReductionMode.Standard, inCar: true, strongInCar: false));
        Assert.Equal(MicNoiseReductionMode.Off,
            MicNoiseReductionPolicy.ResolveEffective(MicNoiseReductionMode.Strong, inCar: true, strongInCar: false));
        Assert.Equal(MicNoiseReductionMode.Standard,
            MicNoiseReductionPolicy.ResolveEffective(MicNoiseReductionMode.Standard, inCar: false, strongInCar: true));
    }

    [Fact]
    public void Policy_ShouldUseDeviceNoiseSuppressor_OnlyForStandard()
    {
        Assert.False(MicNoiseReductionPolicy.ShouldUseDeviceNoiseSuppressor(MicNoiseReductionMode.Off));
        Assert.True(MicNoiseReductionPolicy.ShouldUseDeviceNoiseSuppressor(MicNoiseReductionMode.Standard));
        Assert.False(MicNoiseReductionPolicy.ShouldUseDeviceNoiseSuppressor(MicNoiseReductionMode.Strong));
    }

    // ----- 2. SpectralVoiceDenoiser Tests -----

    [Fact]
    public void Denoiser_BypassSpectralGain_ReconstructsSineWithUnityColaGain()
    {
        var d = new SpectralVoiceDenoiser { BypassSpectralGain = true };
        long n = 0;
        var lastIn = Array.Empty<float>();
        var lastOut = Array.Empty<float>();

        for (int f = 0; f < 20; f++)
        {
            var buf = new float[Frame];
            for (int i = 0; i < Frame; i++, n++)
                buf[i] = (float)(10000.0 * Math.Sin(2 * Math.PI * 1000.0 * n / AudioFormat.SampleRate));
            lastIn = (float[])buf.Clone();
            d.Process(buf);
            lastOut = buf;
        }

        double errDb = Math.Abs(RmsDb(lastOut) - RmsDb(lastIn));
        Assert.True(errDb < 0.1, $"COLA unity error was {errDb:F3} dB");
    }

    [Fact]
    public void Denoiser_Silence_StaysExactSilence_WithZeroVoiceProbability()
    {
        var d = new SpectralVoiceDenoiser();
        var buf = new float[Frame];
        for (int f = 0; f < 20; f++)
        {
            Array.Clear(buf);
            d.Process(buf);
            Assert.All(buf, s => Assert.Equal(0f, s));
            Assert.Equal(0.0, d.VoiceProbability, 6);
        }
    }

    [Fact]
    public void Denoiser_AttenuatesBroadbandRoadNoise_AfterConvergence()
    {
        var d = new SpectralVoiceDenoiser();
        var rng = new Random(42);

        double lastOutDb = 0;
        for (int f = 0; f < 40; f++) // 800 ms
        {
            var buf = MakeNoiseFrame(rng, -25.0);
            d.Process(buf);
            Assert.All(buf, s => Assert.True(float.IsFinite(s)));
            if (f >= 30) lastOutDb = RmsDb(buf);
        }

        Assert.True(lastOutDb <= -37.0, $"Broadband noise at -25 dBFS only attenuated to {lastOutDb:F1} dBFS");
    }

    [Fact]
    public void Denoiser_IsolatesVoicedHarmonicsOverBroadbandNoise()
    {
        var d = new SpectralVoiceDenoiser();
        var rng = new Random(7);
        long sampleIdx = 0;

        // Prime noise floor with 500 ms of cabin noise (-28 dBFS)
        for (int f = 0; f < 25; f++)
            d.Process(MakeNoiseFrame(rng, -28.0));

        // Measure pure noise output level after convergence
        double noiseOutSum = 0;
        for (int f = 0; f < 10; f++)
        {
            var nFrame = MakeNoiseFrame(rng, -28.0);
            d.Process(nFrame);
            noiseOutSum += Math.Pow(10.0, RmsDb(nFrame) / 10.0);
        }
        double noiseOutDb = 10.0 * Math.Log10(noiseOutSum / 10.0);

        // Now feed voiced speech (-20 dBFS) + noise (-28 dBFS) => input SNR = +8 dB
        double mixOutSum = 0;
        double maxVp = 0;
        for (int f = 0; f < 20; f++)
        {
            var speech = MakeVoicedHarmonicsFrame(ref sampleIdx, -20.0);
            var noise = MakeNoiseFrame(rng, -28.0);
            for (int i = 0; i < Frame; i++) speech[i] += noise[i];
            d.Process(speech);
            if (f >= 10)
                mixOutSum += Math.Pow(10.0, RmsDb(speech) / 10.0);
            maxVp = Math.Max(maxVp, d.VoiceProbability);
        }
        double mixOutDb = 10.0 * Math.Log10(mixOutSum / 10.0);
        double outSnr = mixOutDb - noiseOutDb;

        Assert.True(outSnr >= 16.0, $"Expected output SNR >= 16 dB (8 dB improvement over +8 dB input), got {outSnr:F1} dB");
        Assert.True(maxVp > 0.5, $"Expected VoiceProbability > 0.5 on voiced speech, got {maxVp:F2}");
    }

    [Fact]
    public void Denoiser_ImpulseBlanker_AttenuatesShortSpikes()
    {
        var d = new SpectralVoiceDenoiser { BypassSpectralGain = true };
        var rng = new Random(99);

        // Warm up envelope on quiet noise (-45 dBFS)
        for (int f = 0; f < 10; f++)
            d.Process(MakeNoiseFrame(rng, -45.0));

        // Inject a 2-sample full-scale click
        var frame = MakeNoiseFrame(rng, -45.0);
        frame[40] = 28000f;
        frame[41] = -28000f;

        // Run a couple more frames to flush STFT 12 ms FIFO latency
        d.Process(frame);
        float maxOut = frame.Max(Math.Abs);
        for (int f = 0; f < 3; f++)
        {
            var tail = MakeNoiseFrame(rng, -45.0);
            d.Process(tail);
            maxOut = Math.Max(maxOut, tail.Max(Math.Abs));
        }

        Assert.True(maxOut < 12000f, $"Impulse spike was only clamped to {maxOut:F0}");
    }

    // ----- 3. MicProcessor Standard & Strong Tests -----

    [Theory]
    [InlineData(MicNoiseReductionMode.Standard)]
    [InlineData(MicNoiseReductionMode.Strong)]
    public void MicProcessor_HighwayCabinNoise_DoesNotPumpAgc_AndAttenuatesPauses(MicNoiseReductionMode mode)
    {
        var p = new MicProcessor(new MicProcessorOptions { NoiseReduction = mode });
        var rng = new Random(123);

        short[] lastOut = [];
        for (int f = 0; f < 100; f++) // 2 seconds of -30 dBFS broadband cabin noise
        {
            lastOut = MakeNoiseShortFrame(rng, -30.0);
            p.Process(lastOut);
        }

        // AGC must NOT chase -30 dBFS cabin noise up toward -21 dBFS
        Assert.True(p.CurrentGainDb <= 1.0, $"AGC pumped cabin noise in {mode}: gain={p.CurrentGainDb:F1} dB");
        // Expander + denoiser must attenuate the noise below its -30 dBFS input level
        Assert.True(RmsDb(lastOut) < -36.0, $"Noise not attenuated in {mode}: output={RmsDb(lastOut):F1} dBFS");
    }

    [Theory]
    [InlineData(MicNoiseReductionMode.Standard)]
    [InlineData(MicNoiseReductionMode.Strong)]
    public void MicProcessor_SpeechOverCabinNoise_KeepsSpeechClear_AndHoldsBriefTails(MicNoiseReductionMode mode)
    {
        var p = new MicProcessor(new MicProcessorOptions { NoiseReduction = mode });
        var rng = new Random(55);
        long sampleIdx = 0;

        // 1 s of -32 dBFS road noise
        for (int f = 0; f < 50; f++)
            p.Process(MakeNoiseShortFrame(rng, -32.0));

        // 0.6 s of speech (-18 dBFS) + road noise (-32 dBFS)
        short[] lastSpeech = [];
        for (int f = 0; f < 30; f++)
        {
            var sp = MakeVoicedHarmonicsFrame(ref sampleIdx, -18.0);
            var ns = MakeNoiseFrame(rng, -32.0);
            var mix = new short[Frame];
            for (int i = 0; i < Frame; i++)
                mix[i] = (short)Math.Clamp(Math.Round(sp[i] + ns[i]), short.MinValue, short.MaxValue);
            p.Process(mix);
            lastSpeech = mix;
        }
        double speechDb = RmsDb(lastSpeech);

        // Immediately check 1 frame into pause (within 160 ms hold): shouldn't hard-chop immediately
        var holdFrame = MakeNoiseShortFrame(rng, -32.0);
        p.Process(holdFrame);
        Assert.InRange(speechDb, -25.0, -14.0);

        // After 1 s of pause, noise is attenuated again
        short[] afterPause = [];
        for (int f = 0; f < 50; f++)
        {
            afterPause = MakeNoiseShortFrame(rng, -32.0);
            p.Process(afterPause);
        }
        Assert.True(RmsDb(afterPause) < speechDb - 15.0,
            $"Pause ({RmsDb(afterPause):F1} dBFS) not sufficiently below speech ({speechDb:F1} dBFS) in {mode}");
    }

    [Fact]
    public void MicProcessor_LiveModeSwitching_ProducesFiniteAudio()
    {
        var p = new MicProcessor(new MicProcessorOptions { NoiseReduction = MicNoiseReductionMode.Off });
        var rng = new Random(77);

        foreach (var mode in new[] { MicNoiseReductionMode.Standard, MicNoiseReductionMode.Strong, MicNoiseReductionMode.Off })
        {
            p.NoiseReduction = mode;
            for (int f = 0; f < 10; f++)
            {
                var frame = MakeNoiseShortFrame(rng, -28.0);
                p.Process(frame);
                Assert.All(frame, s => Assert.InRange((int)s, short.MinValue, short.MaxValue));
            }
        }
    }

    // ----- Noise reduction must never make a transmission effectively silent -----

    [Theory]
    [InlineData(MicNoiseReductionMode.Standard)]
    [InlineData(MicNoiseReductionMode.Strong)]
    public void MicProcessor_VoiceAlreadyPresentWhenMicOpens_IsNeverBuried(MicNoiseReductionMode mode)
    {
        // With "open the microphone only while keyed", processing restarts on every over,
        // so there may be no noise-only audio to learn from before the first word.
        var p = new MicProcessor(new MicProcessorOptions { NoiseReduction = mode });
        long index = 0;
        double sumDb = 0;
        int measured = 0;
        for (int f = 0; f < 150; f++)
        {
            var voice = MakeVoicedHarmonicsFrame(ref index, -30.0);
            var frame = new short[Frame];
            for (int i = 0; i < Frame; i++) frame[i] = (short)Math.Round(voice[i]);
            p.Process(frame);
            if (f >= 100) { sumDb += RmsDb(frame); measured++; }
        }

        double outDb = sumDb / measured;
        Assert.True(outDb > -45.0, $"{mode}: -30 dBFS input left the processor at {outDb:F1} dBFS");
    }

    [Fact]
    public async Task NodeRuntime_InCar_UsesNoNoiseReductionUnlessStrongWasChosen()
    {
        string path = Path.Combine(Path.GetTempPath(), "nodex-nr-car-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            // A settings file written by 1.38 carries the old always-on key; it must not switch Strong on.
            await File.WriteAllTextAsync(path, "{\"nodeNumber\":\"55553\",\"registerOnStartup\":false,\"autoStrongNoiseReductionInCar\":true}");
            var config = new NodeConfigService(new JsonFileSettingsStore(path), new InMemorySecretStore());
            await using var rt = new NodeRuntime(config, () => new FakeAudioDevice());
            await rt.StartAsync();
            Assert.Equal("55553", rt.Config.Settings.NodeNumber);

            rt.SetInCar(true);
            Assert.Equal(MicNoiseReductionMode.Off, rt.LiveMicNoiseReduction);
        }
        finally
        {
            foreach (string f in new[] { path, path + ".tmp" })
                try { File.Delete(f); } catch (IOException) { }
        }
    }

    // ----- 4. Runtime, SettingsViewModel & SettingsTransfer Tests -----

    [Fact]
    public async Task NodeRuntime_SetInCar_UpgradesStandardToStrong_AndPreservesExplicitOff()
    {
        string path = Path.Combine(Path.GetTempPath(), "nodex-nr-rt-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var store = new JsonFileSettingsStore(path);
            var config = new NodeConfigService(store, new InMemorySecretStore());
            await config.SaveAsync(new NodeSettings
            {
                NodeNumber = "55553",
                RegisterOnStartup = false,
                MicNoiseReduction = MicNoiseReductionMode.Standard,
                StrongNoiseReductionInCar = true
            }, "pw");

            await using var rt = new NodeRuntime(config, () => new FakeAudioDevice());
            await rt.StartAsync();

            var events = new List<MicNoiseReductionMode>();
            rt.MicNoiseReductionChanged += m => events.Add(m);

            Assert.Equal(MicNoiseReductionMode.Standard, rt.LiveMicNoiseReduction);

            rt.SetInCar(true);
            Assert.Equal(MicNoiseReductionMode.Strong, rt.LiveMicNoiseReduction);
            Assert.Equal([MicNoiseReductionMode.Strong], events);

            rt.SetInCar(false);
            Assert.Equal(MicNoiseReductionMode.Standard, rt.LiveMicNoiseReduction);
            Assert.Equal([MicNoiseReductionMode.Strong, MicNoiseReductionMode.Standard], events);

            // Explicit Off must stay Off even while in the car
            await config.SaveAsync(new NodeSettings
            {
                NodeNumber = "55553",
                RegisterOnStartup = false,
                MicNoiseReduction = MicNoiseReductionMode.Off,
                StrongNoiseReductionInCar = true
            }, "pw");
            rt.SetInCar(true);
            Assert.Equal(MicNoiseReductionMode.Off, rt.LiveMicNoiseReduction);
        }
        finally
        {
            foreach (string f in new[] { path, path + ".tmp" })
                try { File.Delete(f); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task SettingsViewModel_RoundTripsNoiseReductionSettings()
    {
        string path = Path.Combine(Path.GetTempPath(), "nodex-nr-vm-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var config = new NodeConfigService(new JsonFileSettingsStore(path), new InMemorySecretStore());
            var vm = new SettingsViewModel(config);
            vm.NodeNumber = "55553";
            vm.Password = "Sup3rSecret";
            vm.MicNoiseReductionIndex = (int)MicNoiseReductionMode.Strong;
            vm.StrongNoiseReductionInCar = false;
            await vm.SaveCommand.ExecuteAsync(null);
            Assert.False(vm.HasError);

            var reloaded = new SettingsViewModel(config);
            await reloaded.LoadAsync();
            Assert.Equal((int)MicNoiseReductionMode.Strong, reloaded.MicNoiseReductionIndex);
            Assert.False(reloaded.StrongNoiseReductionInCar);
        }
        finally
        {
            foreach (string f in new[] { path, path + ".tmp" })
                try { File.Delete(f); } catch (IOException) { }
        }
    }

    [Fact]
    public void SettingsTransfer_PreservesAndSanitizesNoiseReduction()
    {
        var settings = new NodeSettings
        {
            NodeNumber = "523802",
            MicNoiseReduction = MicNoiseReductionMode.Strong,
            StrongNoiseReductionInCar = false
        };
        string json = SettingsTransfer.Export(settings);
        var imported = SettingsTransfer.TryImport(json);

        Assert.True(imported.Success);
        Assert.Equal(MicNoiseReductionMode.Strong, imported.Settings!.MicNoiseReduction);
        Assert.False(imported.Settings.StrongNoiseReductionInCar);

        string badJson = json.Replace("\"micNoiseReduction\": 2", "\"micNoiseReduction\": 99", StringComparison.OrdinalIgnoreCase);
        var sanitized = SettingsTransfer.TryImport(badJson);
        Assert.True(sanitized.Success);
        Assert.Equal(MicNoiseReductionMode.Standard, sanitized.Settings!.MicNoiseReduction);
    }
}
