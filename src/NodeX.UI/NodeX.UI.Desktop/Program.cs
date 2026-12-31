using System;
using Avalonia;
using NodeX.Core.Audio;
using NodeX.UI.Desktop.Audio;
using NodeX.UI.Desktop.Security;

namespace NodeX.UI.Desktop;

sealed class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        string? link = Array.Find(args, a => a.StartsWith("nodex://", StringComparison.OrdinalIgnoreCase));

        // Which NodeX this is (§4.11): "--profile Node 2" runs a separate node with its own data folder.
        string? profile = NodeX.Core.Settings.AppProfiles.ParseArgs(args, out string? profileError);
        if (profileError != null)
        {
            Console.Error.WriteLine($"NodeX: unusable profile name ({profileError})");
            return;
        }
        NodeX.Core.Settings.AppProfiles.Use(profile);
        string pipe = DeepLinkForwarder.PipeNameFor(profile);

        // A clicked nodex:// link starts a new process. If NodeX is already running, hand the link to it and quit,
        // so only one copy registers the node (§4.9). No running copy: carry on and show the link here.
        if (link != null && DeepLinkForwarder.TrySend(pipe, link, TimeSpan.FromMilliseconds(500)))
            return;

        // One window per profile: a second launch of the same profile brings the open one forward and quits, so the
        // same node is never registered twice from this PC (§4.11).
        if (!TryClaimProfile(profile))
        {
            DeepLinkForwarder.TrySend(pipe, DeepLinkForwarder.FocusRequest, TimeSpan.FromSeconds(3));
            return;
        }

        ConfigureServices();
        if (link != null) AppServices.DeliverDeepLink(link);
        // Clicked links always open the main profile, so only the main profile claims them.
        if (OperatingSystem.IsWindows() && profile == null) WindowsLinkRegistration.EnsureRegistered();
        _ = System.Threading.Tasks.Task.Run(() => DeepLinkForwarder.RunServerAsync(
            pipe, OnForwardedLink, System.Threading.CancellationToken.None, BringToFront));

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Held for the life of the process; marks this profile as open.
    private static System.Threading.Mutex? _profileMutex;

    /// <summary>True when no other NodeX window of this user has <paramref name="profile"/> open.</summary>
    private static bool TryClaimProfile(string? profile)
    {
        try
        {
            _profileMutex = new System.Threading.Mutex(true, ProfileMutexName(profile), out bool createdNew);
            return createdNew;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.IO.IOException or System.Threading.WaitHandleCannotBeOpenedException)
        {
            // The check itself failed: start rather than refuse to open.
            return true;
        }
    }

    /// <summary>The per-user mutex that marks <paramref name="profile"/> as open (null = main).</summary>
    private static string ProfileMutexName(string? profile)
    {
        string user = new string(Array.ConvertAll((Environment.UserName ?? "user").ToCharArray(),
            c => char.IsAsciiLetterOrDigit(c) ? c : '_'));
        return $"NodeX.UI.Desktop.instance.{user}.{NodeX.Core.Settings.AppProfiles.Key(profile)}";
    }

    /// <summary>True when some NodeX window of this user has <paramref name="profile"/> open (Settings → Remove).</summary>
    private static bool IsProfileOpen(string? profile)
    {
        try
        {
            if (!System.Threading.Mutex.TryOpenExisting(ProfileMutexName(profile), out var m)) return false;
            m.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.IO.IOException)
        {
            // Exists but cannot be opened: treat it as open, so a folder in use is never deleted.
            return true;
        }
    }

    /// <summary>A link forwarded by a second launch: open the confirmation form and bring the window forward.</summary>
    private static void OnForwardedLink(string link)
    {
        AppServices.DeliverDeepLink(link);
        BringToFront();
    }

    /// <summary>Restores and activates the main window (another launch asked for this profile).</summary>
    private static void BringToFront()
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow: { } w })
            {
                if (w.WindowState == Avalonia.Controls.WindowState.Minimized) w.WindowState = Avalonia.Controls.WindowState.Normal;
                w.Activate();
            }
        });
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static string? _portAudioProblem;
    private static bool _portAudioChecked;

    /// <summary>
    /// Windows uses NAudio. Linux/macOS use PortAudio; if its native library will not load (typically a missing
    /// libjack on Linux) the app falls back to silent audio, as before, so signalling and registration still work,
    /// and the reason goes to the diagnostic log once.
    /// </summary>
    private static IAudioDeviceService CreateAudioDevice()
    {
        // Devices chosen in Settings apply to the next link. A saved name that is no longer plugged in
        // falls back to the system default.
        var settings = AppServices.Runtime.Config.Settings;
        int inDev = DesktopAudioDevices.Resolve(settings.InputDeviceId, input: true);
        int outDev = DesktopAudioDevices.Resolve(settings.OutputDeviceId, input: false);
        if (!string.IsNullOrEmpty(settings.InputDeviceId) && inDev < 0)
            NodeX.Core.Diagnostics.DiagnosticLog.Default.Info("audio", $"Microphone '{settings.InputDeviceId}' not found; using the system default.");
        if (!string.IsNullOrEmpty(settings.OutputDeviceId) && outDev < 0)
            NodeX.Core.Diagnostics.DiagnosticLog.Default.Info("audio", $"Speaker '{settings.OutputDeviceId}' not found; using the system default.");

        if (OperatingSystem.IsWindows()) return new NAudioDeviceService(inDev, outDev);

        if (!_portAudioChecked)
        {
            _portAudioChecked = true;
            _portAudioProblem = PortAudioDeviceService.CheckAvailable();
            if (_portAudioProblem != null)
                NodeX.Core.Diagnostics.DiagnosticLog.Default.Info("audio", "No sound: " + _portAudioProblem);
        }
        return _portAudioProblem == null ? new PortAudioDeviceService(inDev, outDev) : new NullAudioDeviceService();
    }

    /// <summary>
    /// Supplies the desktop's secure storage and audio backend. Audio uses NAudio (WASAPI) on Windows
    /// and PortAudio (ALSA / CoreAudio) on Linux and macOS.
    /// </summary>
    private static void ConfigureServices()
    {
        AppServices.BleTransport = new NodeX.Core.DesktopBlePttTransport(new Bluetooth.SimpleBleCentral());
        AppServices.Initialize(
            new ProtectedFileSecretStore(),
            CreateAudioDevice,
            // Privacy: open the microphone only while keyed (+3 s hold-off), not for the whole connection.
            new NodeX.Core.Audio.NodeAudioEngineOptions { OpenMicOnlyWhileKeyed = true });

        AppServices.AudioDeviceLister = DesktopAudioDevices.List;

        AppServices.DesktopKeyPtt = true;

        // Run another node: each profile is its own window with its own node number and password (§4.11).
        AppServices.ProfileOpener = DesktopProfiles.Open;
        if (OperatingSystem.IsWindows()) AppServices.ProfileShortcutCreator = DesktopProfiles.CreateDesktopShortcut;
        AppServices.ProfileIsOpen = IsProfileOpen;
        if (OperatingSystem.IsWindows()) AppServices.ProfileShortcutRemover = DesktopProfiles.RemoveDesktopShortcut;
        AppServices.HardwareKeyNamer = code =>
            code >= NodeX.Core.HardwarePttMapper.DesktopKeyBase
                ? ((Avalonia.Input.Key)(code - NodeX.Core.HardwarePttMapper.DesktopKeyBase)).ToString()
                : $"Key {code}";

        // Desktop "send logs": show the log file in the file manager; the user attaches it to an e-mail.
        AppServices.LogSharer = (path, _) => RevealFileInManager(path);
        AppServices.AudioFileSharer = (path, _) => RevealFileInManager(path);
    }

    private static System.Threading.Tasks.Task RevealFileInManager(string path)
    {
        var psi = OperatingSystem.IsWindows()
            ? new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{path}\"")
            : OperatingSystem.IsMacOS()
                ? new System.Diagnostics.ProcessStartInfo("open", $"-R \"{path}\"")
                : new System.Diagnostics.ProcessStartInfo("xdg-open", $"\"{System.IO.Path.GetDirectoryName(path)}\"");
        psi.UseShellExecute = false;
        System.Diagnostics.Process.Start(psi);
        return System.Threading.Tasks.Task.CompletedTask;
    }
}
