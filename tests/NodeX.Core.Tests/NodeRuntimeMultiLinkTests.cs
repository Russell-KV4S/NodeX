using System.Net;
using System.Text;
using NodeX.Core.Audio;
using NodeX.Core.Settings;
using static NodeX.Core.Iax2Protocol;

namespace NodeX.Core.Tests;

/// <summary>Several nodes linked at once: one transmit node, the rest listen-only.</summary>
public class NodeRuntimeMultiLinkTests : IDisposable
{
    private readonly string _settingsPath = Path.Combine(Path.GetTempPath(), "nodex-ml-" + Guid.NewGuid().ToString("N") + ".json");
    private readonly InMemorySecretStore _secrets = new();
    // Nodes 2000, 3000 ... 10000: MaxLinks of them plus one more to prove the limit.
    private readonly Dictionary<string, FakeIaxRemote> _remotes =
        Enumerable.Range(2, 9).ToDictionary(i => (i * 1000).ToString(), _ => new FakeIaxRemote());
    private readonly FakeNetworkMonitor _net = new();
    private readonly List<FakeAudioDevice> _devices = [];

    public void Dispose()
    {
        foreach (var r in _remotes.Values) r.Dispose();
        foreach (string f in new[] { _settingsPath, _settingsPath + ".tmp" })
            try { File.Delete(f); } catch (IOException) { }
    }

    private sealed class OkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"ipaddr":"203.0.113.9","port":4569,"refresh":0,"data":"successfully registered"}""",
                    Encoding.UTF8, "application/json")
            });
    }

    private static readonly ReconnectPolicy FastPolicy = new()
    {
        InitialDelay = TimeSpan.FromMilliseconds(40),
        MaxDelay = TimeSpan.FromMilliseconds(160),
        Factor = 2,
        NetworkChangeDebounce = TimeSpan.FromMilliseconds(30),
        RegistrationWait = TimeSpan.FromMilliseconds(800),
        AttemptTimeout = TimeSpan.FromMilliseconds(400)
    };

    private async Task<NodeRuntime> CreateAsync(bool quickKeepAlive = false, bool autoReconnect = true, bool mediaKeyPtt = false)
    {
        var config = new NodeConfigService(new JsonFileSettingsStore(_settingsPath), _secrets);
        await config.SaveAsync(new NodeSettings { NodeNumber = "55553", AutoReconnect = autoReconnect, MediaKeyPtt = mediaKeyPtt }, "pw");

        var resolver = new NodeResolution();
        foreach (var (node, remote) in _remotes) resolver.SetStaticOverride(node, remote.EndPoint);
        var http = new HttpClient(new OkHandler());
        int sessionCount = 0;

        var runtime = new NodeRuntime(
            config,
            audioFactory: () => { var d = new FakeAudioDevice(); lock (_devices) _devices.Add(d); return d; },
            resolver: resolver,
            registrationFactory: cfg => new AslRegistrationService(cfg, http),
            networkMonitor: _net,
            reconnectPolicy: FastPolicy,
            // The fake remotes never PONG: long keep-alives so a link only dies when a test says so.
            // When quickKeepAlive is true, only the first dialled session times out quickly; later links stay up.
            configureSession: s => s.KeepAliveInterval = (quickKeepAlive && Interlocked.Increment(ref sessionCount) == 1)
                ? TimeSpan.FromMilliseconds(40)
                : TimeSpan.FromSeconds(30));
        await runtime.StartAsync();
        return runtime;
    }

    /// <summary>Dials <paramref name="node"/> and completes its handshake.</summary>
    private async Task<NodeLink> LinkAsync(NodeRuntime rt, string node)
    {
        await rt.ConnectAsync(node);
        await _remotes[node].AcceptCallAsync();
        await Wait.UntilAsync(() => rt.Connections.FirstOrDefault(c => c.Node == node)?.Link?.Session.State
                                    == Iax2SessionState.Connected);
        return rt.Connections.Single(c => c.Node == node).Link!;
    }

    private static NodeConnection Conn(NodeRuntime rt, string node) => rt.Connections.Single(c => c.Node == node);

    [Fact]
    public async Task SecondNode_IsAdded_NotSwapped_AndTheFirstStaysTheTransmitNode()
    {
        await using var rt = await CreateAsync();
        var a = await LinkAsync(rt, "2000");
        var b = await LinkAsync(rt, "3000");

        Assert.Equal(2, rt.Links.Count);
        Assert.Equal(["2000", "3000"], rt.Connections.Select(c => c.Node));
        Assert.Equal("2000", rt.TransmitNode);
        Assert.Same(a, rt.Link);                       // Link is the transmit link
        Assert.True(a.Ptt.TransmitEnabled);
        Assert.False(b.Ptt.TransmitEnabled);           // the second is listen-only
        Assert.True(Conn(rt, "2000").IsTransmitTarget);
        Assert.False(Conn(rt, "3000").IsTransmitTarget);
        lock (_devices) Assert.All(_devices, d => Assert.False(d.Disposed));
    }

    [Fact]
    public async Task OnlyTheTransmitLink_CanKey()
    {
        await using var rt = await CreateAsync();
        var a = await LinkAsync(rt, "2000");
        var b = await LinkAsync(rt, "3000");
        var warnings = new List<string>();
        b.Ptt.WarningLogged += warnings.Add;

        await b.Ptt.SetPttStateAsync(true, PttSource.UiButton);
        Assert.False(b.Ptt.IsPttActive);
        Assert.Contains(warnings, w => w.Contains("3000") && w.Contains("listen-only"));

        await a.Ptt.SetPttStateAsync(true, PttSource.UiButton);
        Assert.True(a.Ptt.IsPttActive);
        await a.Ptt.SetPttStateAsync(false, PttSource.UiButton);
    }

    private sealed class MicLoan : IDisposable
    {
        public int Returned;
        public void Dispose() => Returned++;
    }

    [Fact]
    public async Task SpeakerMicButton_HoldsItsMicForTheOver_AndCues()
    {
        await using var rt = await CreateAsync();
        var a = await LinkAsync(rt, "2000");
        var loan = new MicLoan();
        var cues = new List<bool>();
        Task<IDisposable?> Borrow() => Task.FromResult<IDisposable?>(loan);

        await ButtonTransmit.HandleAsync(a.Ptt, true, PttSource.BluetoothBle, Borrow, cues.Add);
        Assert.True(a.Ptt.IsPttActive);
        Assert.Equal(0, loan.Returned);

        await ButtonTransmit.HandleAsync(a.Ptt, false, PttSource.BluetoothBle, Borrow, cues.Add);
        Assert.False(a.Ptt.IsPttActive);
        Assert.Equal(1, loan.Returned);
        Assert.Equal([true, false], cues);
    }

    [Theory]
    [InlineData(PttMode.Momentary, false)]   // let go while the mic was connecting
    [InlineData(PttMode.Momentary, true)]    // button or mic lost
    [InlineData(PttMode.Toggle, true)]
    public async Task SpeakerMicButton_GoneBeforeTheMicConnects_NeverKeys(PttMode mode, bool lost)
    {
        await using var rt = await CreateAsync();
        var a = await LinkAsync(rt, "2000");
        a.Ptt.Mode = mode;
        var loan = new MicLoan();
        var connecting = new TaskCompletionSource<IDisposable?>();
        bool keyed = false;
        a.Ptt.PttStateChanged += (on, _) => keyed |= on;

        var press = ButtonTransmit.HandleAsync(a.Ptt, true, PttSource.BluetoothBle, () => connecting.Task);
        var end = lost
            ? ButtonTransmit.ReleaseAsync(rt)
            : ButtonTransmit.HandleAsync(a.Ptt, false, PttSource.BluetoothBle);
        connecting.SetResult(loan);
        await press;
        await end;

        Assert.False(keyed);
        Assert.Equal(1, loan.Returned);
    }

    [Theory]
    [InlineData(PttSource.MediaKey)]   // the headset button again
    [InlineData(PttSource.UiButton)]   // the on-screen button, the time-out timer and so on
    public async Task HeadsetButton_BorrowsTheHeadsetMic_AndReturnsItOnceWhenTheOverEnds(PttSource endedBy)
    {
        await using var rt = await CreateAsync(mediaKeyPtt: true);
        var a = await LinkAsync(rt, "2000");
        var loan = new MicLoan();
        Task<IDisposable?> Borrow()
        {
            Assert.False(a.Ptt.IsPttActive);   // the mic is switched before going on air
            return Task.FromResult<IDisposable?>(loan);
        }

        Assert.Equal(MediaKeyAction.Key, (await MediaKeyTransmit.ToggleAsync(rt, Borrow)).Action);
        Assert.Equal(0, loan.Returned);

        if (endedBy == PttSource.MediaKey) await MediaKeyTransmit.ToggleAsync(rt, Borrow);
        else await a.Ptt.SetPttStateAsync(false, endedBy);
        Assert.False(a.Ptt.IsPttActive);
        Assert.Equal(1, loan.Returned);

        await a.Ptt.SetPttStateAsync(true, PttSource.UiButton);
        await a.Ptt.SetPttStateAsync(false, PttSource.UiButton);
        Assert.Equal(1, loan.Returned);
    }

    [Fact]
    public async Task HeadsetButton_ReturnsTheHeadsetMic_WhenTheKeyIsRefused()
    {
        await using var rt = await CreateAsync(mediaKeyPtt: true);
        var a = await LinkAsync(rt, "2000");
        var loan = new MicLoan();

        var result = await MediaKeyTransmit.ToggleAsync(rt, () =>
        {
            a.Ptt.TransmitEnabled = false;   // changed while the headset was connecting
            return Task.FromResult<IDisposable?>(loan);
        });

        Assert.Equal(MediaKeyAction.Refuse, result.Action);
        Assert.Equal(1, loan.Returned);
    }

    [Fact]
    public async Task HeadsetRelease_WhileTheMicIsStillConnecting_LeavesNothingOnAir()
    {
        await using var rt = await CreateAsync(mediaKeyPtt: true);
        var a = await LinkAsync(rt, "2000");
        var loan = new MicLoan();
        var connecting = new TaskCompletionSource<IDisposable?>();

        var press = MediaKeyTransmit.ToggleAsync(rt, () => connecting.Task);
        var release = MediaKeyTransmit.UnkeyAsync(rt);   // headset gone
        Assert.False(release.IsCompleted);
        connecting.SetResult(loan);
        await press;
        await release;

        Assert.False(a.Ptt.IsPttActive);
        Assert.Equal(1, loan.Returned);
    }

    [Fact]
    public async Task AnnouncedNode_FollowsTheTransmitChoice()
    {
        await using var rt = await CreateAsync();
        Assert.Null(rt.AnnouncedNode);
        await LinkAsync(rt, "2000");
        await LinkAsync(rt, "3000");
        await Wait.UntilAsync(() => rt.AnnouncedNode == "2000");

        Assert.True(rt.SetTransmitNode("3000"));
        Assert.Equal("3000", rt.AnnouncedNode);
        Assert.True(rt.SetTransmitNode(null));
        Assert.Null(rt.AnnouncedNode);
    }

    [Fact]
    public async Task ChoosingAnotherTransmitNode_ReleasesTheKey_AndMovesTheRight()
    {
        await using var rt = await CreateAsync();
        var a = await LinkAsync(rt, "2000");
        var b = await LinkAsync(rt, "3000");
        await a.Ptt.SetPttStateAsync(true, PttSource.UiButton);

        Assert.True(rt.SetTransmitNode("3000"));

        await Wait.UntilAsync(() => !a.Ptt.IsPttActive);       // the old transmit link was unkeyed
        Assert.Equal("3000", rt.TransmitNode);
        Assert.Same(b, rt.Link);
        Assert.False(a.Ptt.TransmitEnabled);
        await b.Ptt.SetPttStateAsync(true, PttSource.UiButton);
        Assert.True(b.Ptt.IsPttActive);
        await b.Ptt.SetPttStateAsync(false, PttSource.UiButton);
    }

    [Fact]
    public async Task SetTransmitNode_RefusesANodeThatIsNotLinked()
    {
        await using var rt = await CreateAsync();
        await LinkAsync(rt, "2000");

        Assert.False(rt.SetTransmitNode("9999"));
        Assert.Equal("2000", rt.TransmitNode);
    }

    [Fact]
    public async Task HangingUpOneNode_LeavesTheOthers()
    {
        await using var rt = await CreateAsync();
        await LinkAsync(rt, "2000");
        var b = await LinkAsync(rt, "3000");
        var activity = new List<(bool, string?)>();
        rt.LinkActiveChanged += (a, n) => { lock (activity) activity.Add((a, n)); };

        await rt.DisconnectAsync("2000");               // the transmit node, hung up by the user

        Assert.Equal(["3000"], rt.Connections.Select(c => c.Node));
        Assert.Same(b, rt.Links.Single());
        Assert.Equal("3000", rt.TransmitNode);          // one left, and the user caused it: it becomes the transmit node
        Assert.True(b.Ptt.TransmitEnabled);
        lock (activity) Assert.Equal([(true, "3000")], activity);   // still wanted; never went false
    }

    [Fact]
    public async Task WhenTheFarEndDropsTheTransmitNode_NothingIsSilentlyRedirected()
    {
        // Auto-reconnect off: a hang-up right after ACCEPT would otherwise be retried as the "early hang-up" case.
        await using var rt = await CreateAsync(autoReconnect: false);
        await LinkAsync(rt, "2000");
        var b = await LinkAsync(rt, "3000");
        var notices = new List<string>();
        rt.Notice += n => { lock (notices) notices.Add(n); };

        await _remotes["2000"].SendIaxAsync(IaxControlSubclass.Hangup);   // far node hangs up on the transmit link

        await Wait.UntilAsync(() => rt.Connections.Count == 1);
        Assert.Null(rt.TransmitNode);                   // the user must choose again
        Assert.False(b.Ptt.TransmitEnabled);
        Assert.Null(rt.Link);
        lock (notices) Assert.Contains(notices, n => n.Contains("Choose a node to transmit to"));

        Assert.True(rt.SetTransmitNode("3000"));
        Assert.True(b.Ptt.TransmitEnabled);
    }

    [Fact]
    public async Task AtMostMaxLinks_AreAllowed()
    {
        await using var rt = await CreateAsync();
        for (int i = 0; i < NodeRuntime.MaxLinks; i++)
            await LinkAsync(rt, ((i + 2) * 1000).ToString());
        Assert.Equal(NodeRuntime.MaxLinks, rt.Connections.Count);

        string overLimit = ((NodeRuntime.MaxLinks + 2) * 1000).ToString();
        await Assert.ThrowsAsync<InvalidOperationException>(() => rt.ConnectAsync(overLimit));
        Assert.Equal(NodeRuntime.MaxLinks, rt.Connections.Count);
    }

    [Fact]
    public async Task ConnectingTheSameNodeAgain_RedialsOnlyThatNode_KeepingItsChoices()
    {
        await using var rt = await CreateAsync();
        var a1 = await LinkAsync(rt, "2000");
        var b = await LinkAsync(rt, "3000");
        rt.SetMuted("2000", true);
        ushort firstCall = _remotes["2000"].SessionCall;

        await rt.ConnectAsync("2000");
        await _remotes["2000"].WaitForFrameAsync(f => f.FrameType == FrameType.IaxControl
                                                      && f.Subclass == (byte)IaxControlSubclass.New
                                                      && f.SourceCallNumber != firstCall);

        Assert.Equal(2, rt.Connections.Count);
        Assert.NotSame(a1, Conn(rt, "2000").Link);
        Assert.Same(b, Conn(rt, "3000").Link);
        Assert.Equal("2000", rt.TransmitNode);
        Assert.True(Conn(rt, "2000").Muted);
        Assert.True(Conn(rt, "2000").Link!.Audio.Muted);   // the mute carried over to the new call
    }

    [Fact]
    public async Task Mute_AppliesToThatLinkOnly_AndSurvivesInTheConnection()
    {
        await using var rt = await CreateAsync();
        var a = await LinkAsync(rt, "2000");
        var b = await LinkAsync(rt, "3000");
        int changes = 0;
        rt.ConnectionsChanged += () => Interlocked.Increment(ref changes);

        rt.SetMuted("3000", true);

        Assert.False(a.Audio.Muted);
        Assert.True(b.Audio.Muted);
        Assert.True(Conn(rt, "3000").Muted);
        Assert.True(changes > 0);

        rt.SetMuted("3000", false);
        Assert.False(b.Audio.Muted);
    }

    [Fact]
    public async Task EachLinkGetsItsOwnAudioDevice_AndOnlyHangingUpReleasesIt()
    {
        await using var rt = await CreateAsync();
        await LinkAsync(rt, "2000");
        await LinkAsync(rt, "3000");
        lock (_devices) Assert.Equal(2, _devices.Count);

        await rt.DisconnectAsync("3000");

        lock (_devices)
        {
            Assert.False(_devices[0].Disposed);
            Assert.True(_devices[1].Disposed);
        }
    }

    [Fact]
    public async Task DisconnectAll_HangsUpEveryLink_AndClearsTheTransmitNode()
    {
        await using var rt = await CreateAsync();
        await LinkAsync(rt, "2000");
        await LinkAsync(rt, "3000");

        await rt.DisconnectAsync();

        Assert.Empty(rt.Connections);
        Assert.Empty(rt.Links);
        Assert.Null(rt.TransmitNode);
        Assert.Null(rt.Link);
        lock (_devices) Assert.All(_devices, d => Assert.True(d.Disposed));
    }

    [Fact]
    public async Task OneLinkLost_RecoversWhileTheOtherStaysUp()
    {
        await using var rt = await CreateAsync(quickKeepAlive: true);
        var a = await LinkAsync(rt, "2000");
        var b = await LinkAsync(rt, "3000");
        ushort firstCall = _remotes["2000"].SessionCall;

        // Keep node 3000 alive by answering its pings; node 2000 stays silent and is declared lost.
        using var cts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                while (!cts.IsCancellationRequested)
                {
                    var f = await _remotes["3000"].ReceiveFrameAsync(500);
                    if (f.FrameType == FrameType.IaxControl && f.Subclass == (byte)IaxControlSubclass.Ping)
                        await _remotes["3000"].SendIaxAsync(IaxControlSubclass.Pong, f.Timestamp);
                }
            }
            catch (Exception) { }
        });

        await _remotes["2000"].WaitForFrameAsync(f => f.FrameType == FrameType.IaxControl
                                                      && f.Subclass == (byte)IaxControlSubclass.New
                                                      && f.SourceCallNumber != firstCall, 5000);
        await _remotes["2000"].SendIaxAsync(IaxControlSubclass.Accept);

        await Wait.UntilAsync(() => Conn(rt, "2000").Link is { } l && !ReferenceEquals(l, a)
                                    && l.Session.State == Iax2SessionState.Connected);
        cts.Cancel();

        Assert.Same(b, Conn(rt, "3000").Link);
        Assert.Equal(2, rt.Connections.Count);
        Assert.Equal("2000", rt.TransmitNode);          // its transmit choice survived the outage
    }

    private sealed class SlowDirectoryHandler(
        IReadOnlyDictionary<string, FakeIaxRemote> remotes,
        Func<string, CancellationToken, Task> waitAsync) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string node = request.RequestUri!.AbsolutePath.Split('/').Last();
            await waitAsync(node, ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "{\"node\":{\"ipaddr\":\"127.0.0.1\",\"port\":" + remotes[node].EndPoint.Port + ",\"callsign\":\"W1AW\"}}",
                    Encoding.UTF8, "application/json")
            };
        }
    }

    /// <summary>A runtime whose directory lookup pauses until <paramref name="waitAsync"/> completes or is cancelled.</summary>
    private async Task<NodeRuntime> CreateWithSlowResolveAsync(
        Func<string, CancellationToken, Task> waitAsync, bool autoReconnect = true)
    {
        var config = new NodeConfigService(new JsonFileSettingsStore(_settingsPath), _secrets);
        await config.SaveAsync(new NodeSettings { NodeNumber = "55553", AutoReconnect = autoReconnect }, "pw");
        // DNS fallback is faked as "no such host": a failed directory lookup must never reach a real ASL node.
        var resolver = new NodeResolution(new HttpClient(new SlowDirectoryHandler(_remotes, waitAsync)),
            dnsResolver: (_, _) => Task.FromResult(Array.Empty<IPAddress>()))
        {
            PortProbe = null,
            DnsPort = null
        };

        var runtime = new NodeRuntime(
            config,
            audioFactory: () => { var d = new FakeAudioDevice(); lock (_devices) _devices.Add(d); return d; },
            resolver: resolver,
            registrationFactory: cfg => new AslRegistrationService(cfg, new HttpClient(new OkHandler())),
            networkMonitor: _net,
            reconnectPolicy: FastPolicy,
            configureSession: s => s.KeepAliveInterval = TimeSpan.FromSeconds(30));
        await runtime.StartAsync();
        await Wait.UntilAsync(() => runtime.IsRegistered);
        return runtime;
    }

    private sealed class DirectoryHandler(Func<int> port) : HttpMessageHandler
    {
        public int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Requests);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "{\"node\":{\"ipaddr\":\"127.0.0.1\",\"port\":" + port() + ",\"callsign\":\"W1AW\"}}",
                    Encoding.UTF8, "application/json")
            });
        }
    }

    [Fact]
    public async Task ReconnectAfterTheNodeMovedAddress_LooksItUpAgain_InsteadOfRedialingTheCachedOne()
    {
        // Node 2000 is found through the directory (not a static override), so its address is cached for 15 minutes.
        var oldHome = _remotes["2000"];
        var newHome = _remotes["3000"];
        var current = oldHome;
        var directory = new DirectoryHandler(() => Volatile.Read(ref current).EndPoint.Port);
        var resolver = new NodeResolution(new HttpClient(directory)) { PortProbe = null, DnsPort = null };

        var config = new NodeConfigService(new JsonFileSettingsStore(_settingsPath), _secrets);
        await config.SaveAsync(new NodeSettings { NodeNumber = "55553" }, "pw");
        int sessionsCreated = 0;
        await using var rt = new NodeRuntime(
            config,
            audioFactory: () => new FakeAudioDevice(),
            resolver: resolver,
            registrationFactory: cfg => new AslRegistrationService(cfg, new HttpClient(new OkHandler())),
            networkMonitor: _net,
            reconnectPolicy: FastPolicy,
            // Only the first session (to oldHome) uses a 40 ms keep-alive so it times out after connecting;
            // subsequent sessions use 30 s so newHome stays connected once reached.
            configureSession: s => s.KeepAliveInterval = Interlocked.Increment(ref sessionsCreated) == 1
                ? TimeSpan.FromMilliseconds(40)
                : TimeSpan.FromSeconds(30));
        await rt.StartAsync();

        await rt.ConnectAsync("2000");
        Assert.Equal(1, Volatile.Read(ref directory.Requests));

        // The node's public address changes while the first call is cached; the old one goes quiet after accepting,
        // so the link is lost and re-dialled.
        Volatile.Write(ref current, newHome);
        await oldHome.AcceptCallAsync();
        await Wait.UntilAsync(() => Conn(rt, "2000").Link != null);

        // First retry: the cached (old) address, which never answers. That failure must drop the cached address,
        // so the next retry asks the directory again and reaches the node at its new home.
        // The retry cycle (400 ms attempt timeout on the cached address, back-off, fresh lookup) can exceed the
        // default 3 s on a loaded CI runner, so this wait is generous.
        await newHome.AcceptCallAsync(timeoutMs: 15000);
        await Wait.UntilAsync(() => rt.Connections.FirstOrDefault(c => c.Node == "2000")?.Link is { } l
                                    && l.Session.State == Iax2SessionState.Connected
                                    && l.Target.EndPoint.Port == newHome.EndPoint.Port);
        Assert.True(Volatile.Read(ref directory.Requests) >= 2);
    }

    [Fact]
    public async Task HangUpDuringPendingResolve_CancelsTheConnect_AndNothingIsDialled()
    {
        await using var rt = await CreateWithSlowResolveAsync((_, ct) => Task.Delay(Timeout.Infinite, ct));
        int linksCreated = 0;
        rt.LinkAdded += _ => Interlocked.Increment(ref linksCreated);

        var connect = rt.ConnectAsync("2000");                      // blocked inside ResolveNodeAsync
        await Wait.UntilAsync(() => rt.Connections.Count == 1);     // the row is on screen, so it can be hung up
        await rt.DisconnectAsync("2000");

        // The connect ends promptly and reports that it was cancelled.
        var finished = await Task.WhenAny(connect, Task.Delay(5000));
        Assert.Same(connect, finished);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connect);

        await Task.Delay(200);
        Assert.Empty(rt.Connections);
        Assert.Empty(rt.Links);
        Assert.Equal(0, Volatile.Read(ref linksCreated));           // no hidden call that the user cannot hang up
        Assert.Null(rt.TransmitNode);
        lock (_devices) Assert.Empty(_devices);                     // no audio device was opened for it
        await Assert.ThrowsAnyAsync<Exception>(() => _remotes["2000"].ReceiveFrameAsync(200));   // nothing reached the node
    }

    [Fact]
    public async Task DisconnectAllDuringPendingResolve_CancelsEveryPendingConnect()
    {
        await using var rt = await CreateWithSlowResolveAsync((_, ct) => Task.Delay(Timeout.Infinite, ct));

        var first = rt.ConnectAsync("2000");
        var second = rt.ConnectAsync("3000");
        await Wait.UntilAsync(() => rt.Connections.Count == 2);
        await rt.DisconnectAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(5)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Empty(rt.Connections);
        Assert.Empty(rt.Links);
    }

    [Fact]
    public async Task AFailedDial_DoesNotMoveTransmitToTheSurvivingNode()
    {
        // 2000 is requested first (so it owns transmit) but its lookup is held, then fails; 3000 connects listen-only
        // meanwhile. The failure is not a user hang-up, so 3000 must not silently become the transmit node.
        // Auto-reconnect off, so the failed node is dropped (with it on, it is kept and retried: see below).
        var lookupGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var rt = await CreateWithSlowResolveAsync(async (node, ct) =>
        {
            if (node != "2000") return;
            await lookupGate.Task.WaitAsync(ct);
            throw new HttpRequestException("directory unreachable");
        }, autoReconnect: false);
        var notices = new List<string>();
        rt.Notice += n => { lock (notices) notices.Add(n); };

        var first = rt.ConnectAsync("2000");
        await Wait.UntilAsync(() => rt.Connections.Count == 1);
        Assert.Equal("2000", rt.TransmitNode);

        await rt.ConnectAsync("3000");
        await _remotes["3000"].AcceptCallAsync();
        await Wait.UntilAsync(() => rt.Connections.FirstOrDefault(c => c.Node == "3000")?.Link?.Session.State
                                    == Iax2SessionState.Connected);
        var b = Conn(rt, "3000").Link!;
        Assert.False(b.Ptt.TransmitEnabled);

        lookupGate.SetResult();
        try { await first.WaitAsync(TimeSpan.FromSeconds(5)); } catch (Exception) { /* the failure itself is reported */ }
        await Wait.UntilAsync(() => rt.Connections.Count == 1 && rt.Connections[0].Node == "3000");

        Assert.Null(rt.TransmitNode);
        Assert.False(b.Ptt.TransmitEnabled);
        lock (notices) Assert.Contains(notices, n => n.Contains("Choose a node to transmit to"));
    }

    [Fact]
    public async Task APublicNodeThatCannotBeFound_IsKeptAndRetried_UntilTheUserDisconnects()
    {
        // 2026-11-21 review: with auto-reconnect on, a public node with no directory/DNS result used to vanish at
        // once. "Retry until you disconnect" applies to it as it already did to private hosts.
        await using var rt = await CreateWithSlowResolveAsync((_, _) => throw new HttpRequestException("no such node"));
        var errors = new List<string>();
        rt.ErrorOccurred += e => { lock (errors) errors.Add(e); };

        Assert.Null(await rt.ConnectAsync("2000"));
        Assert.Single(rt.Connections);
        await Wait.UntilAsync(() => Conn(rt, "2000").Reconnect.Active);
        lock (errors) Assert.Contains(errors, e => e.Contains("Cannot find node 2000") && e.Contains("keep trying"));

        await rt.DisconnectAsync("2000");
        Assert.Empty(rt.Connections);
    }

    [Fact]
    public async Task TwoConnectsForTheSameNodeAtOnce_MakeOneCall_AndDisconnectAllLeavesNothingRunning()
    {
        // Phone and car (or a double tap) asking for the same node while its lookup is pending used to publish two
        // calls; one escaped Disconnect all (2026-11-21 review).
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var rt = await CreateWithSlowResolveAsync((_, ct) => gate.Task.WaitAsync(ct));
        var added = new List<NodeLink>();
        rt.LinkAdded += l => { lock (added) added.Add(l); };

        var first = rt.ConnectAsync("2000");
        var second = rt.ConnectAsync("2000");
        await Wait.UntilAsync(() => rt.Connections.Count == 1);
        gate.SetResult();

        await _remotes["2000"].AcceptCallAsync();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAnyAsync<Exception>(() => _remotes["2000"].WaitForFrameAsync(
            f => f.FrameType == FrameType.IaxControl && f.Subclass == (byte)IaxControlSubclass.New, 400));

        lock (added) Assert.Single(added);
        await rt.DisconnectAsync();
        Assert.Empty(rt.Connections);
        lock (added) Assert.All(added, l => Assert.Equal(Iax2SessionState.Disconnected, l.Session.State));
    }

    [Fact]
    public async Task ARejectDuringReconnect_StopsReconnecting()
    {
        // Spec 4.6: an explicit REJECT is final, also when it answers a reconnect (it used to be retried forever).
        await using var rt = await CreateAsync(quickKeepAlive: true);
        await LinkAsync(rt, "2000");
        ushort firstCall = _remotes["2000"].SessionCall;
        var errors = new List<string>();
        rt.ErrorOccurred += e => { lock (errors) errors.Add(e); };

        var redial = await _remotes["2000"].WaitForFrameAsync(f => f.FrameType == FrameType.IaxControl
            && f.Subclass == (byte)IaxControlSubclass.New && f.SourceCallNumber != firstCall, 5000);
        await _remotes["2000"].SendIaxAsync(IaxControlSubclass.Reject);

        await Wait.UntilAsync(() => rt.Connections.Count == 0);
        lock (errors) Assert.Contains(errors, e => e.Contains("rejected the connection"));
        await Assert.ThrowsAnyAsync<Exception>(() => _remotes["2000"].WaitForFrameAsync(
            f => f.FrameType == FrameType.IaxControl && f.Subclass == (byte)IaxControlSubclass.New
                 && f.SourceCallNumber != redial.SourceCallNumber, 800));
    }

    [Fact]
    public async Task TurningAutoReconnectOff_StopsARetryThatIsAlreadyRunning()
    {
        await using var rt = await CreateAsync(quickKeepAlive: true);
        await LinkAsync(rt, "2000");
        ushort firstCall = _remotes["2000"].SessionCall;

        // The link is lost and the first retry goes unanswered; then the user turns auto-reconnect off.
        var retry = await _remotes["2000"].WaitForFrameAsync(f => f.FrameType == FrameType.IaxControl
            && f.Subclass == (byte)IaxControlSubclass.New && f.SourceCallNumber != firstCall, 5000);
        await rt.ApplyConfigAsync(rt.Config with { Settings = rt.Config.Settings with { AutoReconnect = false } });

        await Wait.UntilAsync(() => rt.Connections.Count == 0);
        await Assert.ThrowsAnyAsync<Exception>(() => _remotes["2000"].WaitForFrameAsync(
            f => f.FrameType == FrameType.IaxControl && f.Subclass == (byte)IaxControlSubclass.New
                 && f.SourceCallNumber != retry.SourceCallNumber, 1000));
    }

    [Fact]
    public async Task AfterACancelledConnect_TheSameNodeCanBeConnectedAgain()
    {
        int attempt = 0;
        await using var rt = await CreateWithSlowResolveAsync((_, ct) =>
            Interlocked.Increment(ref attempt) == 1 ? Task.Delay(Timeout.Infinite, ct) : Task.CompletedTask);

        var cancelled = rt.ConnectAsync("2000");
        await Wait.UntilAsync(() => rt.Connections.Count == 1);
        await rt.DisconnectAsync("2000");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.WaitAsync(TimeSpan.FromSeconds(5)));

        var link = await LinkAsync(rt, "2000");
        Assert.Equal(Iax2SessionState.Connected, link.Session.State);
        Assert.Equal("2000", rt.TransmitNode);
        Assert.Single(rt.Links);
    }

    [Fact]
    public async Task LinkActivity_TracksUnmutedRxVoiceOnlyAndLocalTx_SkipsMuted_AndFeedsCarBrowse()
    {
        await using var rt = await CreateAsync();
        var txLink = await LinkAsync(rt, "2000");
        await LinkAsync(rt, "3000");
        await LinkAsync(rt, "4000");
        await LinkAsync(rt, "5000");

        // Muted node receives RX status without recording activity sequence.
        rt.SetMuted("3000", true);
        await _remotes["3000"].SendControlAsync(ControlSubclass.AstControlKey);
        await Wait.UntilAsync(() => rt.RxActivity.IsReceiving("3000"));
        Assert.Equal(0, Conn(rt, "3000").LastActivitySeq);

        // Unmuted KEY raises activity sequence on node 4000.
        await _remotes["4000"].SendControlAsync(ControlSubclass.AstControlKey);
        await Wait.UntilAsync(() => Conn(rt, "4000").LastActivitySeq > 0);
        long seq4000 = Conn(rt, "4000").LastActivitySeq;

        // Voice-only loud frame without KEY raises activity sequence on node 5000.
        await _remotes["5000"].SendAsync(FrameType.Voice, 0x04, 20, new byte[160]);
        await Wait.UntilAsync(() => Conn(rt, "5000").LastActivitySeq > seq4000);
        long seq5000 = Conn(rt, "5000").LastActivitySeq;

        // Local PTT transmission moves transmit node 2000 ahead of everything else.
        await txLink.Ptt.SetPttStateAsync(true, PttSource.UiButton);
        await Wait.UntilAsync(() => Conn(rt, "2000").LastActivitySeq > seq5000);
        await txLink.Ptt.SetPttStateAsync(false, PttSource.UiButton);

        var carItems = CarBrowse.BuildActiveItems(rt.Config.Settings, rt.Connections, rt.TransmitNode,
            rt.RxActivity.Talking().ToHashSet());
        Assert.Equal(
            [
                CarBrowse.ActivePrefix + "2000",
                CarBrowse.ActivePrefix + "5000",
                CarBrowse.ActivePrefix + "4000",
                CarBrowse.ActivePrefix + "3000",
                CarBrowse.DisconnectAllId
            ],
            carItems.Select(i => i.MediaId));
    }
}
