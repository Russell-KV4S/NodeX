using System;
﻿using System.Collections.Generic;
using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Window;
using Avalonia;
using Avalonia.Android;

namespace NodeX.UI.Android;

[global::Android.Content.ContentProvider(["com.kv4s.nodex.audio"], Exported = false, GrantUriPermissions = true)]
[MetaData("android.support.FILE_PROVIDER_PATHS", Resource = "@xml/audio_share_paths")]
public class AudioShareFileProvider : AndroidX.Core.Content.FileProvider;

[Activity(
    Label = "NodeX",
    Theme = "@style/MyTheme.NoActionBar",
    Icon = "@mipmap/ic_launcher",
    RoundIcon = "@mipmap/ic_launcher_round",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
[IntentFilter(
    new[] { global::Android.Content.Intent.ActionView },
    Categories = new[] { global::Android.Content.Intent.CategoryDefault, global::Android.Content.Intent.CategoryBrowsable },
    DataScheme = "nodex",
    DataHost = "add")]
public class MainActivity : AvaloniaMainActivity
{
    private const int PermissionRequestCode = 1001;

    private bool _micPermanentlyDenied;
    private bool _wasPaused;

    /// <summary>The visible activity, so "Exit NodeX" can close it.</summary>
    public static MainActivity? Current { get; private set; }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // Declare what this phone supports BEFORE the base class builds the UI: Settings reads these flags when its
        // controls are created, and a flag set afterwards left the phone-button mapper (and the speaker and log
        // options) hidden.
        Current = this;
        AppServices.HardwareKeysSupported = true;
        AppServices.HardwareKeyNamer = code =>
        {
            string name = global::Android.Views.KeyEvent.KeyCodeToString((global::Android.Views.Keycode)code) ?? "";
            name = name.Replace("KEYCODE_", "").Replace('_', ' ').ToLowerInvariant();
            return name.Length == 0 ? $"Key {code}" : char.ToUpperInvariant(name[0]) + name[1..];
        };
        AppServices.MicrophonePermissionRequester = RequestMicrophoneOrOpenSettings;
        AppServices.PermissionsRequester = () => RequestRuntimePermissions(fromSettings: true);
        AppServices.LocationPermissionRequester = () => RunOnUiThread(RequestLocation);
        AppServices.IdReminderNotifier = due => NodeForegroundService.NotifyIdReminder(ApplicationContext!, due);
        AppServices.HapticFeedback = active =>
        {
            try
            {
                Window?.DecorView?.PerformHapticFeedback(active
                    ? global::Android.Views.FeedbackConstants.KeyboardTap
                    : OperatingSystem.IsAndroidVersionAtLeast(27)
                        ? global::Android.Views.FeedbackConstants.VirtualKeyRelease
                        : global::Android.Views.FeedbackConstants.VirtualKey);
            }
            catch (Exception) { }
        };
        AppServices.ExitHandler = () => AndroidAppExit.Finish(this);
        AppServices.SpeakerphoneSetter = speaker => AndroidAudioRoute.SetSpeaker(ApplicationContext ?? this, speaker);
        AppServices.LogSharer = ShareLogText;
        AppServices.AudioFileSharer = ShareAudioFile;

        base.OnCreate(savedInstanceState);
        RegisterBackCallback();
        RequestRuntimePermissions();
        UpdateMicrophoneState();
        HandleDeepLinkIntent(Intent);
    }

    protected override void OnNewIntent(global::Android.Content.Intent? intent)
    {
        base.OnNewIntent(intent);
        HandleDeepLinkIntent(intent);
    }

    private static void HandleDeepLinkIntent(global::Android.Content.Intent? intent)
    {
        string? data = intent?.DataString;
        if (!string.IsNullOrWhiteSpace(data) && data.StartsWith("nodex://", StringComparison.OrdinalIgnoreCase))
            AppServices.DeliverDeepLink(data);
    }

    protected override void OnPause()
    {
        _wasPaused = true;
        base.OnPause();
    }

    protected override void OnResume()
    {
        base.OnResume();
        AppServices.NotifyScreenResumed();
        UpdateMicrophoneState();   // the user may have granted it in system settings meanwhile
        NodeForegroundService.RetryMicrophone();   // a link dialled from the car could not get the microphone until now
        MaybeAskBatteryExemption();
#if !PLAY_STORE
        _ = AppServices.Updates.CheckAutomaticallyAsync();
#endif
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus && _wasPaused)
        {
            _wasPaused = false;
            AppServices.RequestViewResumeRefresh();
        }
    }

    public override void OnConfigurationChanged(global::Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        AppServices.RequestViewResumeRefresh();
    }

    /// <summary>
    /// Back closes an open panel, otherwise it only hides the app: NodeX keeps running (and stays registered) in the
    /// background. Quitting is the explicit "Exit NodeX" menu item.
    /// </summary>
    /// <summary>
    /// Android 13+ with predictive back never calls OnBackPressed, so Back skipped our tab/overlay handling and just
    /// hid the app. Registering a dispatcher callback routes every Back press through the same logic on every version.
    /// </summary>
    private void RegisterBackCallback()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33)) return;
        OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(0, new BackCallback(this));
    }

    private sealed class BackCallback(MainActivity activity) : Java.Lang.Object, IOnBackInvokedCallback
    {
        public void OnBackInvoked() => activity.HandleBack();
    }

    private void HandleBack()
    {
        if (AppServices.BackHandler?.Invoke() == true) return;
        MoveTaskToBack(true);
    }

#pragma warning disable CA1422 // OnBackPressed is the portable route; predictive back is not enabled
    public override void OnBackPressed()
    {
        HandleBack();
    }
#pragma warning restore CA1422

    /// <summary>
    /// Offers every key to the PTT mapper first: the mapped phone button (or the key being learned) is consumed here,
    /// everything else goes on as normal. Only works while this screen is in front.
    /// </summary>
    public override bool DispatchKeyEvent(global::Android.Views.KeyEvent? e)
    {
        if (e != null)
        {
            bool down = e.Action == global::Android.Views.KeyEventActions.Down;
            bool up = e.Action == global::Android.Views.KeyEventActions.Up;
            if ((down || up) && e.RepeatCount == 0) LogKey(e, down);
            if ((down || up) && AppServices.HardwarePtt.OnKey((int)e.KeyCode, down, e.RepeatCount > 0)) return true;
        }
        return base.DispatchKeyEvent(e);
    }

    /// <summary>
    /// Records each button press NodeX receives, so a "my PTT button isn't detected" report (2026-12-07, a MAXo
    /// phone's PTT key, code 58) can show whether the phone delivers the key to NodeX at all. Keys that type a
    /// character are left out so typed text never lands in a shared log.
    /// </summary>
    private static void LogKey(global::Android.Views.KeyEvent e, bool down)
    {
        try
        {
            if (e.IsPrintingKey) return;
            int code = (int)e.KeyCode;
            string device = e.Device?.Name ?? "?";
            NodeX.Core.Diagnostics.DiagnosticLog.Default.Info("key",
                $"{(down ? "down" : "up")} {code} {AppServices.NameKey(code)} scan={e.ScanCode} device={device} " +
                $"mapped={AppServices.HardwarePtt.MappedKey} learning={AppServices.HardwarePtt.IsLearning}");
        }
        catch (Exception) { }
    }

    protected override void OnDestroy()
    {
        if (ReferenceEquals(Current, this)) Current = null;
        base.OnDestroy();
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);

        // Denied with no further prompt allowed ("Don't ask again"): only system settings can fix it.
        _micPermanentlyDenied = CheckSelfPermission(global::Android.Manifest.Permission.RecordAudio) != Permission.Granted
                                && !ShouldShowRequestPermissionRationale(global::Android.Manifest.Permission.RecordAudio);
        UpdateMicrophoneState();
    }

    /// <summary>Without the microphone the node still connects and listens; only transmit is turned off.</summary>
    /// <summary>
    /// Opens the Android share sheet with the log as plain text (e-mail body, note, chat...). Text rather than a
    /// file attachment keeps this free of a FileProvider; the size is capped by <see cref="AppServices.ShareTextLimit"/>.
    /// The full copy stays in the app's private storage.
    /// </summary>
    private System.Threading.Tasks.Task ShareLogText(string path, string text)
    {
        var send = new global::Android.Content.Intent(global::Android.Content.Intent.ActionSend);
        send.SetType("text/plain");
        send.PutExtra(global::Android.Content.Intent.ExtraSubject, $"NodeX log {DateTime.Now:yyyy-MM-dd HH:mm}");
        send.PutExtra(global::Android.Content.Intent.ExtraText, text);
        StartActivity(global::Android.Content.Intent.CreateChooser(send, "Send NodeX log"));
        return System.Threading.Tasks.Task.CompletedTask;
    }

    private System.Threading.Tasks.Task ShareAudioFile(string path, string title)
    {
        if (CacheDir == null || !System.IO.File.Exists(path)) return System.Threading.Tasks.Task.CompletedTask;
        string shareDir = System.IO.Path.Combine(CacheDir.AbsolutePath, "shared_audio");
        System.IO.Directory.CreateDirectory(shareDir);
        string dest = System.IO.Path.Combine(shareDir, System.IO.Path.GetFileName(path));
        System.IO.File.Copy(path, dest, overwrite: true);

        var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(this, "com.kv4s.nodex.audio", new Java.IO.File(dest));
        var send = new global::Android.Content.Intent(global::Android.Content.Intent.ActionSend);
        send.SetType("audio/wav");
        send.PutExtra(global::Android.Content.Intent.ExtraStream, uri);
        send.PutExtra(global::Android.Content.Intent.ExtraSubject, title);
        send.AddFlags(global::Android.Content.ActivityFlags.GrantReadUriPermission);
        StartActivity(global::Android.Content.Intent.CreateChooser(send, "Share audio clip"));
        return System.Threading.Tasks.Task.CompletedTask;
    }

    // Google Play's prominent disclosure: shown in the app, before the system prompt, when the APRS beacon is saved
    // as on. Nothing reads the location for APRS until the user agrees, even if Android already granted it.
    private void RequestLocation()
    {
        if (AndroidLocationSource.Consented(this) && AndroidLocationSource.PermissionGranted(this)) return;
        using var builder = new AlertDialog.Builder(this);
        builder.SetTitle("Share your location on APRS?");
        builder.SetMessage("NodeX collects location data to post your position to APRS, so it shows on maps such as aprs.fi, even when the app is closed or not in use (while NodeX keeps running in the background with your node registered or linked).\n\n" +
            "It is sent with your APRS callsign to the APRS server you chose, without encryption. Positions on APRS are public, are kept as history and may be transmitted over radio.\n\n" +
            "To stop, turn off APRS position in Settings or exit NodeX.");
        builder.SetPositiveButton("Agree", (_, _) =>
        {
            AndroidLocationSource.SetConsented(this);
            if (AndroidLocationSource.PermissionGranted(this)) NodeForegroundService.RetryMicrophone();
            else RequestPermissions([global::Android.Manifest.Permission.AccessFineLocation,
                global::Android.Manifest.Permission.AccessCoarseLocation], PermissionRequestCode);
        });
        builder.SetNegativeButton("Not now", (_, _) => { });
        builder.Show();
    }

    private void UpdateMicrophoneState() =>
        AppServices.Runtime.Transmit.MicrophoneAllowed =
            CheckSelfPermission(global::Android.Manifest.Permission.RecordAudio) == Permission.Granted;

    private void RequestMicrophoneOrOpenSettings()
    {
        ExplainPermissions("Microphone access",
            "NodeX needs the microphone to send your voice while you press PTT. You can keep listening without granting access. If access was blocked permanently, Continue opens this app's system settings.", RequestMicrophoneCore);
    }

    private void ExplainPermissions(string title, string message, Action? proceed = null)
    {
        using var builder = new AlertDialog.Builder(this);
        builder.SetTitle(title);
        builder.SetMessage(message);
        builder.SetPositiveButton(proceed == null ? "OK" : "Continue", (_, _) => proceed?.Invoke());
        if (proceed != null) builder.SetNegativeButton("Not now", (_, _) => { });
        builder.Show();
    }

    private void RequestMicrophoneCore()
    {
        if (_micPermanentlyDenied)
        {
            var intent = new global::Android.Content.Intent(
                global::Android.Provider.Settings.ActionApplicationDetailsSettings,
                global::Android.Net.Uri.FromParts("package", PackageName, null));
            StartActivity(intent);
        }
        else
        {
            RequestPermissions([global::Android.Manifest.Permission.RecordAudio], PermissionRequestCode);
        }
    }

    /// <summary>
    /// A link that must survive for hours is killed by aggressive OEM battery managers unless the app is
    /// exempt from battery optimisation. Ask once, and only once a link is actually up (so the request has
    /// obvious context); Android shows its own system dialog.
    /// </summary>
    private void MaybeAskBatteryExemption()
    {
        if (!NodeForegroundService.IsRunning) return;

        var prefs = GetSharedPreferences("nodex_prefs", global::Android.Content.FileCreationMode.Private);
        if (prefs == null || prefs.GetBoolean("battery_exemption_asked", false)) return;

        using var keeper = new AndroidBackgroundKeeper(this);
        if (keeper.IsIgnoringBatteryOptimizations) return;

        prefs.Edit()?.PutBoolean("battery_exemption_asked", true)?.Apply();
        try { StartActivity(keeper.CreateBatteryOptimizationExemptionIntent()); }
        catch (global::Android.Content.ActivityNotFoundException) { /* no such settings screen on this device */ }
    }

    /// <summary>
    /// Microphone (to talk), notifications (the "NodeX connected" foreground-service notice) and
    /// Bluetooth (headsets and PTT buttons). Without the microphone the node can still listen.
    /// </summary>
    private void RequestRuntimePermissions(bool fromSettings = false)
    {
        var wanted = new List<string> { global::Android.Manifest.Permission.RecordAudio };
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            wanted.Add(global::Android.Manifest.Permission.PostNotifications);
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
        {
            wanted.Add(global::Android.Manifest.Permission.BluetoothConnect);
            wanted.Add(global::Android.Manifest.Permission.BluetoothScan);   // finding a BLE PTT button
        }
        else
        {
            wanted.Add(global::Android.Manifest.Permission.AccessFineLocation);   // Android 11 and older need it to scan
        }

        var missing = wanted.FindAll(p => CheckSelfPermission(p) != Permission.Granted);
        if (missing.Count > 0)
        {
            var prefs = GetSharedPreferences("nodex_prefs", global::Android.Content.FileCreationMode.Private);
            bool explained = prefs?.GetBoolean("permissions_explained", false) == true;
            bool requested = prefs?.GetBoolean("permissions_requested", false) == true;
            if (explained && !fromSettings) return;
            prefs?.Edit()?.PutBoolean("permissions_explained", true)?.Apply();
            ExplainPermissions("Choose NodeX permissions",
                "Microphone lets you transmit; denying it still lets you listen. Notifications show link status and ID reminders. Bluetooth finds your PTT button; Android 11 and older also require location permission for scanning, and NodeX reads your location only if you turn on APRS position. You can change these later in Settings → Permissions and privacy.", () =>
                {
                    if (requested && missing.Exists(p => !ShouldShowRequestPermissionRationale(p)))
                    {
                        StartActivity(new global::Android.Content.Intent(
                            global::Android.Provider.Settings.ActionApplicationDetailsSettings,
                            global::Android.Net.Uri.FromParts("package", PackageName, null)));
                    }
                    else
                    {
                        prefs?.Edit()?.PutBoolean("permissions_requested", true)?.Apply();
                        RequestPermissions(missing.ToArray(), PermissionRequestCode);
                    }
                });
        }
        else if (fromSettings)
            ExplainPermissions("NodeX permissions",
                "Microphone, notifications and Bluetooth permissions are allowed. You can change access in Android's app settings.");
    }
}
