using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NodeX.Core;
using NodeX.Core.Audio;
using NodeX.Core.Diagnostics;
using NodeX.Core.Settings;

namespace NodeX.UI;

/// <summary>
/// Composition root shared by all platform heads. Each head calls <see cref="Initialize"/> once, early
/// (before Avalonia starts), supplying its platform pieces: secure storage and an audio backend.
/// </summary>
public static class AppServices
{
    /// <summary>Set by a head that can read the position (Android); null hides the APRS settings.</summary>
    public static NodeX.Core.Aprs.ILocationSource? LocationSource { get; set; }

    /// <summary>Shows the location disclosure if not yet agreed to, then asks the OS for access if needed.</summary>
    public static Action? LocationPermissionRequester { get; set; }

    public static NodeX.Core.Aprs.AprsBeacon? AprsBeacon { get; private set; }

    public static ViewModels.AppUpdateViewModel Updates { get; set; } = new();
    private static NodeRuntime? _runtime;
    private static AudioHistoryStore? _audioHistory;
    private static AudioClipRecorder? _audioRecorder;
    private static AudioClipPlayer? _audioPlayer;
    private static NodeX.Core.Cast.CastSessionManager? _cast;
    private static readonly object Gate = new();

    /// <summary>Set by Android head so Chromecast mDNS discovery can hold a Wi-Fi multicast lock while scanning.</summary>
    public static Func<IDisposable?>? MulticastLockAcquirer { get; set; }

    /// <summary>Shared Chromecast screen &amp; sound session manager (works on Desktop and Android).</summary>
    public static NodeX.Core.Cast.CastSessionManager Cast
    {
        get
        {
            lock (Gate)
            {
                return _cast ??= new NodeX.Core.Cast.CastSessionManager(
                    Runtime,
                    iconProvider: LoadCastIcon,
                    multicastLockAcquirer: () => MulticastLockAcquirer?.Invoke());
            }
        }
    }

    private static byte[]? LoadCastIcon()
    {
        try
        {
            var uri = new Uri("avares://NodeX.UI/Assets/nodex-mark.png");
            if (!Avalonia.Platform.AssetLoader.Exists(uri)) return null;
            using var stream = Avalonia.Platform.AssetLoader.Open(uri);
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Local Zello-style audio clip history store (WAV files under app data).</summary>
    public static AudioHistoryStore AudioHistory
    {
        get
        {
            lock (Gate)
            {
                return _audioHistory ??= new AudioHistoryStore(
                    Path.Combine(Path.GetTempPath(), "NodeX-preview-history"));
            }
        }
    }

    /// <summary>True on platforms that provide native extra speaker boost (Android LoudnessEnhancer).</summary>
    public static bool RxLoudnessBoostSupported { get; set; }

    /// <summary>Local speaker-only clip replay engine (never keys PTT or touches IAX2).</summary>
    public static AudioClipPlayer AudioPlayer
    {
        get
        {
            lock (Gate)
            {
                return _audioPlayer ??= new AudioClipPlayer(() => new NullAudioDeviceService());
            }
        }
    }

    private static EchoTest? _echoTest;

    /// <summary>
    /// Local microphone echo test (Settings → Audio). Never transmits: it only has the audio device factory, and it
    /// stops itself whenever a link is about to key (<see cref="TransmitPolicy.KeyStarting"/>).
    /// </summary>
    public static EchoTest EchoTest
    {
        get
        {
            lock (Gate)
            {
                return _echoTest ??= new EchoTest(() => new NullAudioDeviceService());
            }
        }
    }

    /// <summary>Shares or reveals a saved WAV clip file (Android share sheet; desktop file manager).</summary>
    public static Func<string, string, Task>? AudioFileSharer { get; set; }

    /// <summary>The application-wide runtime. Falls back to an in-memory, silent one (designer/previews).</summary>
    public static NodeRuntime Runtime
    {
        get
        {
            lock (Gate)
            {
                return _runtime ??= Create(
                    new MemorySettingsStore(),
                    new InMemorySecretStore(),
                    () => new NullAudioDeviceService(),
                    audioOptions: null);
            }
        }
    }

    /// <summary>
    /// Set by a platform head that can ask the OS for microphone access (Android): shows the system prompt, or
    /// opens the app's permission settings if the prompt was permanently declined. Null where not applicable.
    /// </summary>
    public static Action? MicrophonePermissionRequester { get; set; }

    /// <summary>Opens permission explanations and the platform's permission controls, on user request.</summary>
    public static Action? PermissionsRequester { get; set; }

    /// <summary>
    /// Set by a mobile head (Android/iOS) to post (true) or dismiss (false) an OS notification when the optional
    /// station-ID reminder becomes due while the app may be in the background.
    /// </summary>
    public static Action<bool>? IdReminderNotifier { get; set; }

    /// <summary>Set by <see cref="ViewModels.MainViewModel"/> so a notification action can acknowledge the ID reminder.</summary>
    public static Action? AcknowledgeIdHandler { get; set; }

    /// <summary>
    /// Set by a mobile head (Android/iOS) to provide subtle tactile feedback when PTT keys (true) or unkeys (false).
    /// </summary>
    public static Action<bool>? HapticFeedback { get; set; }

    /// <summary>
    /// Set by a head whose audio backend can choose between devices (desktop): lists the microphones and speakers
    /// for the Settings pickers. Null where the OS decides (Android/iOS), which hides the pickers.
    /// </summary>
    public static Func<AudioDeviceCatalog>? AudioDeviceLister { get; set; }

    /// <summary>
    /// How a head ends the process after <see cref="NodeRuntime.ExitAsync"/> (Android: finish the task and kill the
    /// process). Null on desktop, where the app lifetime is shut down instead.
    /// </summary>
    public static Action? ExitHandler { get; set; }

    /// <summary>False where an app may not quit itself (iOS): the "Exit" menu item is hidden there.</summary>
    public static bool CanExit { get; set; } = true;

    /// <summary>
    /// Asks the UI to handle the Back button: returns true if it closed something (a full-screen panel). When it
    /// returns false the platform head moves the app to the background instead of quitting.
    /// </summary>
    public static Func<bool>? BackHandler { get; set; }

    /// <summary>Set by the main view: Back on a phone tab other than Radio returns to the previous tab (true if it did).</summary>
    public static Func<bool>? TabBackHandler { get; set; }

    /// <summary>
    /// Incoming <c>nodex://add?...</c> link received before the main view model subscribed; consumed once on startup.
    /// Never connects or saves automatically — always opens the pre-filled confirmation screen (§4.9).
    /// </summary>
    public static string? PendingDeepLink { get; private set; }

    /// <summary>Raised when the OS hands a <c>nodex://</c> link to the running app.</summary>
    public static event Action<string>? DeepLinkReceived;

    /// <summary>Raised when the OS returns the app to the foreground or changes window configuration, so views can drop stale layout/surface caches.</summary>
    public static event Action? ViewResumeRefreshRequested;

    /// <summary>Asks any attached main view to re-measure, re-arrange and repaint after resuming from the background.</summary>
    public static void RequestViewResumeRefresh() => ViewResumeRefreshRequested?.Invoke();

    /// <summary>Raised by a platform head when its screen is in front again. See <see cref="NotifyScreenResumed"/>.</summary>
    public static event Action? ScreenResumed;

    /// <summary>
    /// Android calls this from every <c>OnResume</c>. Avalonia's <c>Activated</c> event is not enough there: when the
    /// system destroyed the activity in the background (the foreground service keeps the process alive), the rebuilt
    /// activity is only subscribed after its <c>OnStart</c> has already raised it, so the app stayed "backgrounded"
    /// with the Radio screen's ordering and RX timers off.
    /// </summary>
    public static void NotifyScreenResumed() => ScreenResumed?.Invoke();

    /// <summary>Delivers a <c>nodex://</c> URI from a platform head (Android intent, desktop protocol handler).</summary>
    public static void DeliverDeepLink(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) return;
        string trimmed = uri.Trim();
        var handler = DeepLinkReceived;
        if (handler != null) handler(trimmed);
        else PendingDeepLink = trimmed;
    }

    /// <summary>Takes and clears any deep link that arrived before the UI was ready.</summary>
    public static string? ConsumePendingDeepLink()
    {
        string? link = PendingDeepLink;
        PendingDeepLink = null;
        return link;
    }

    /// <summary>
    /// Set by a head that can switch the audio output (Android): true = loudspeaker, false = phone earpiece (or a
    /// connected headset). Returns whether the switch worked. Null where the platform has one output.
    /// </summary>
    public static Func<bool, bool>? SpeakerphoneSetter { get; set; }

    /// <summary>
    /// Set by a head that can hand the troubleshooting log to the user (Android: the share sheet, desktop: show the
    /// file). Receives the path of a shareable copy and the log text (capped for message bodies). Null = not supported.
    /// </summary>
    public static Func<string, string, Task>? LogSharer { get; set; }

    /// <summary>Largest log text handed to <see cref="LogSharer"/>; message bodies and Android intents have size limits.</summary>
    public const int ShareTextLimit = 120_000;

    /// <summary>
    /// The newest part of the log, put first in the shared text (see <see cref="DiagnosticLog.ReadForSharing"/>):
    /// small enough to survive an app that keeps only the start of a long message.
    /// </summary>
    public const int ShareRecentChars = 20_000;

    /// <summary>
    /// Packages the troubleshooting log and passes it to the head's <see cref="LogSharer"/>. Returns a sentence for the
    /// user: what happened, or why nothing did.
    /// </summary>
    public static async Task<string> ShareLogsAsync()
    {
        var log = DiagnosticLog.Default;
        if (LogSharer is not { } sharer) return "Sending logs isn't available on this device.";

        string? path = log.CreateShareFile();
        if (path == null) return "There is no log yet. Use the app for a while, then try again.";

        try
        {
            await sharer(path, log.ReadForSharing(ShareTextLimit, ShareRecentChars));
            return "Log ready to send. It includes your node number, callsign and IP addresses but never your password.";
        }
        catch (Exception ex)
        {
            return $"Could not share the log: {ex.Message}";
        }
    }

    /// <summary>The phone button mapped to push-to-talk; the platform head feeds key events to it.</summary>
    public static HardwarePttMapper HardwarePtt { get; } = new();

    /// <summary>True where a head can deliver hardware key events (Android), so Settings offers the mapping.</summary>
    public static bool HardwareKeysSupported { get; set; }

    /// <summary>True on desktop: a keyboard key (or a USB pedal or button that types one) can be chosen as push-to-talk.</summary>
    public static bool DesktopKeyPtt { get; set; }

    /// <summary>
    /// Desktop: opens another profile (null = main) in its own window (§4.11); returns an error message or null.
    /// Null where profiles are not offered (phones), which hides "Run another node" in Settings.
    /// </summary>
    public static Func<string?, string?>? ProfileOpener { get; set; }

    /// <summary>Windows: puts a desktop shortcut that opens a profile; returns an error message or null.</summary>
    public static Func<string, string?>? ProfileShortcutCreator { get; set; }

    /// <summary>Desktop: true when a profile's window is open now, so Settings will not delete it from under it.</summary>
    public static Func<string?, bool>? ProfileIsOpen { get; set; }

    /// <summary>Windows: deletes the desktop shortcut of a removed profile, if there is one; returns an error message or null.</summary>
    public static Func<string, string?>? ProfileShortcutRemover { get; set; }

    /// <summary>Turns a key code into a readable name; set by the head. Falls back to "Key n".</summary>
    public static Func<int, string>? HardwareKeyNamer { get; set; }

    public static string NameKey(int code) =>
        code == 0 ? "Not set" : HardwareKeyNamer?.Invoke(code) ?? $"Key {code}";

    /// <summary>Android: switches to the named Bluetooth headset's microphone for a button over, if it needs to.</summary>
    public static Func<string, Task<IDisposable?>>? ButtonMicBorrower { get; set; }

    /// <summary>Android: the beeps for such an over (true = on air, false = ended).</summary>
    public static Action<bool>? ButtonCue { get; set; }

    /// <summary>Set by a head that has Bluetooth LE access (Android) before <see cref="BlePtt"/> is first used.</summary>
    public static IBlePttTransport? BleTransport { get; set; }

    private static BlePttManager? _blePtt;

    /// <summary>The BLE PTT button: connection, Learn wizard and pressed/released events. Unsupported (inert) without a transport.</summary>
    public static BlePttManager BlePtt
    {
        get { lock (Gate) return _blePtt ??= new BlePttManager(BleTransport); }
    }

    /// <summary>Searches the public AllStarLink node list (one shared instance: it caches and paces requests).</summary>
    public static NodeDirectory Directory { get; } = new();

    /// <summary>Which public nodes are in use, for the favourite buttons.</summary>
    public static KeyedNodes KeyedNodes { get; } = new();

    /// <summary>True once a platform head has supplied real services.</summary>
    public static bool IsInitialized { get; private set; }

    /// <param name="secrets">OS-protected storage for the node password.</param>
    /// <param name="audioFactory">Creates a fresh audio device for each link.</param>
    /// <param name="audioOptions">Engine tuning, e.g. the zero-PCM keeper on iOS.</param>
    /// <param name="networkMonitor">Platform network monitor; defaults to the system one.</param>
    /// <param name="settings">Settings store; defaults to a JSON file in the per-user app-data folder.</param>
    public static void Initialize(
        ISecretStore secrets,
        Func<IAudioDeviceService> audioFactory,
        NodeAudioEngineOptions? audioOptions = null,
        ISettingsStore? settings = null,
        INetworkMonitor? networkMonitor = null,
        string? appVersion = null)
    {
        lock (Gate)
        {
            if (IsInitialized) return;

            DiagnosticLog.Default.Configure(Path.Combine(JsonFileSettingsStore.DefaultDirectory, "logs"));
            _version = appVersion ?? AppVersion();
            DiagnosticLog.Default.WriteHeader(_version);

            _runtime = Create(settings ?? new JsonFileSettingsStore(), secrets, audioFactory, audioOptions, networkMonitor);
            _audioHistory = new AudioHistoryStore(Path.Combine(JsonFileSettingsStore.DefaultDirectory, "history"));
            _audioHistory.Load();
            _audioPlayer = new AudioClipPlayer(audioFactory, () => _runtime.LiveRxGain, () => _runtime.LiveRxAutoLevel);
            // Local only: the echo test gets the audio factory and nothing else of the runtime, and lets go of the
            // microphone the instant any link is about to key.
            var runtime = _runtime;
            _echoTest = new EchoTest(audioFactory, () => runtime.Links.Any(l => l.Ptt.IsPttActive));
            runtime.Transmit.KeyStarting += _echoTest.CancelForTransmit;
            _audioRecorder = new AudioClipRecorder(
                _audioHistory,
                () => _runtime.Config.Settings.SaveAudioHistory,
                node => ResolveClipLabel(_runtime, node));
            _runtime.LinkAdded += link => _audioRecorder?.Attach(link);
            _runtime.LinkRemoved += link => _audioRecorder?.Detach(link);
            _runtime.ConfigService.Changed += cfg =>
            {
                if (_audioHistory != null) _audioHistory.MaxClips = cfg.Settings.AudioHistoryMaxClips;
            };
            if (LocationSource is { } location)
            {
                AprsBeacon = new NodeX.Core.Aprs.AprsBeacon(
                    () => runtime.Config.Settings,
                    runtime.ConfigService.GetAprsPasscodeAsync,
                    () => !runtime.HasExited && (runtime.IsRegistered || runtime.Background.IsLinked),
                    location,
                    _version!.Split(' ')[0],
                    linkedNode: () => runtime.AnnouncedNode);
                AprsBeacon.Start();
            }
            IsInitialized = true;
        }
    }

    private static string ResolveClipLabel(NodeRuntime runtime, string node)
    {
        var s = runtime.Config.Settings;
        if (s.FavoriteLabels.TryGetValue(node, out var favLabel) && !string.IsNullOrWhiteSpace(favLabel))
            return favLabel;
        var priv = (s.PrivateNodes ?? []).FirstOrDefault(p => p.Node == node && !string.IsNullOrWhiteSpace(p.Name));
        if (priv?.Name != null) return priv.Name;
        var conn = runtime.Connections.FirstOrDefault(c => c.Node == node);
        if (!string.IsNullOrWhiteSpace(conn?.PrivateName)) return conn.PrivateName!;
        if (!string.IsNullOrWhiteSpace(conn?.Info?.Callsign)) return conn.Info.Callsign.Trim();
        return "";
    }

    /// <summary>The release version for the log header: the entry assembly's version (the head's ApplicationDisplayVersion on Android), not this library's.</summary>
    private static string? _version;

    /// <summary>The same version the log header shows (the head passes its own on Android).</summary>
    public static string VersionText => $"Version {_version ?? AppVersion()}";

    private static string AppVersion()
    {
        try
        {
            var entry = System.Reflection.Assembly.GetEntryAssembly() ?? typeof(AppServices).Assembly;
            string? info = System.Reflection.CustomAttributeExtensions
                .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(entry)?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info)) return info.Split('+')[0];
            return entry.GetName().Version?.ToString() ?? "?";
        }
        catch (Exception) { return "?"; }
    }

    private static NodeRuntime Create(
        ISettingsStore settings,
        ISecretStore secrets,
        Func<IAudioDeviceService> audioFactory,
        NodeAudioEngineOptions? audioOptions,
        INetworkMonitor? networkMonitor = null) =>
        new(new NodeConfigService(settings, secrets), audioFactory, audioOptions: audioOptions, networkMonitor: networkMonitor);

    /// <summary>Best-effort orderly shutdown (unkey, hang up, stop registering) with a time limit.</summary>
    public static void Shutdown(TimeSpan timeout)
    {
        NodeRuntime? runtime;
        AudioClipRecorder? recorder;
        AudioClipPlayer? player;
        EchoTest? echo;
        NodeX.Core.Cast.CastSessionManager? cast;
        lock (Gate)
        {
            runtime = _runtime;
            recorder = _audioRecorder;
            player = _audioPlayer;
            echo = _echoTest;
            cast = _cast;
        }
        var ble = _blePtt;
        if (AprsBeacon is { } aprs) _ = aprs.DisposeAsync();
        if (runtime == null && ble == null && recorder == null && player == null && cast == null && echo == null) return;

        try
        {
            recorder?.Dispose();
            Task.Run(() => Task.WhenAll(
                cast?.DisposeAsync().AsTask() ?? Task.CompletedTask,
                player?.DisposeAsync().AsTask() ?? Task.CompletedTask,
                echo?.DisposeAsync().AsTask() ?? Task.CompletedTask,
                runtime?.DisposeAsync().AsTask() ?? Task.CompletedTask,
                ble?.DisposeAsync().AsTask() ?? Task.CompletedTask)).Wait(timeout);
        }
        catch (Exception) { /* exiting anyway */ }
    }

    private sealed class MemorySettingsStore : ISettingsStore
    {
        private NodeSettings _settings = new();
        public Task<NodeSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(_settings);

        public Task SaveAsync(NodeSettings settings, CancellationToken cancellationToken = default)
        {
            _settings = settings;
            return Task.CompletedTask;
        }
    }
}
