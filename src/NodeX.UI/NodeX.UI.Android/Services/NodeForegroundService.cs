using System;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;
using NodeX.Core;
using NodeX.Core.Settings;

namespace NodeX.UI.Android;

/// <summary>
/// Foreground service that keeps the process alive while NodeX has work to do: a configured node stays
/// registered with AllStarLink (and follows IP changes) even when nothing is linked, and while linked it also
/// holds the CPU/Wi-Fi locks and Bluetooth routing and keeps the audio pipeline alive with the screen off.
/// It runs until the runtime says it is no longer needed, which is only after "Exit NodeX" (or the task is
/// swiped away), so pressing Back leaves it running.
/// <list type="bullet">
/// <item>Idle (registered, nothing linked): <c>specialUse</c> (API 34+) / <c>connectedDevice</c>, no wake lock.</item>
/// <item>Linked: <c>mediaPlayback | connectedDevice</c>, plus <c>microphone</c> when the mic is allowed.</item>
/// </list>
/// </summary>
[Service(
    Name = "com.kv4s.nodex.NodeForegroundService",
    Exported = false,
    ForegroundServiceType = ForegroundService.TypeMicrophone
                            | ForegroundService.TypeMediaPlayback
                            | ForegroundService.TypeConnectedDevice
                            | ForegroundService.TypeSpecialUse
                            | ForegroundService.TypeLocation     // APRS position beacon (§4.12)
                            )]
[Property("android.app.PROPERTY_SPECIAL_USE_FGS_SUBTYPE",
    Value = "Keeps the user's AllStarLink radio node registered and reachable while the app is in the background")]
public sealed class NodeForegroundService : Service
{
    public const string ActionStart = "com.kv4s.nodex.action.START";
    public const string ActionStop = "com.kv4s.nodex.action.STOP";
    public const string ActionDisconnect = "com.kv4s.nodex.action.DISCONNECT";
    public const string ActionExit = "com.kv4s.nodex.action.EXIT";
    public const string ActionAcknowledgeId = "com.kv4s.nodex.action.ACK_ID";

    private const string ChannelId = "nodex_link";
    private const string IdReminderChannelId = "nodex_id_reminder";
    private const int NotificationId = 4569;
    private const int IdReminderNotificationId = 4570;

    private AndroidBackgroundKeeper? _keeper;
    private Action<BackgroundState>? _handler;
    private Action<NodeConfig>? _configHandler;
    private Action? _stationHandler;
    private AndroidHeadsetPtt? _headset;
    private AndroidRadioDucker? _ducker;
    private Action? _carHandler;
    private int? _types;          // the service types of the last successful start; null = not started
    private bool _micGranted;
    private bool _locationRefused;   // Android would not allow the location type; asked again when NodeX is opened
    private bool _carMode;        // the audio route was last set up for a car
    private bool _wasLinked;      // tracks false->true link transitions so DefaultToSpeaker applies before SCO plan
    private static NodeForegroundService? _current;

    // Apply/Shutdown/Teardown run on the main thread (service starts) and on pool threads (runtime, settings and car
    // events). Unserialized, two of them could create or dispose the keeper, headset or ducker at once (2026-11-21
    // review). Monitor is re-entrant, so Apply calling Shutdown is fine.
    private readonly object _applyLock = new();

    public static bool IsRunning { get; private set; }

    /// <summary>
    /// Call when NodeX comes to the front on the phone. If Android refused the microphone while the app was in the
    /// background (a link dialled from the car screen), the service asks again now that it is allowed, so the car's
    /// Talk button and the wheel button start working.
    /// </summary>
    public static void RetryMicrophone()
    {
        var service = _current;
        if (service == null || !IsRunning) return;
        bool needsMic = !service._micGranted && AppServices.Runtime.Background.IsLinked;
        // The APRS beacon's location type may still be missing: just allowed, or refused while in the background.
        bool needsLocation = OperatingSystem.IsAndroidVersionAtLeast(30) && service.LocationWanted()
                             && (service._locationRefused || ((service._types ?? 0) & (int)ForegroundService.TypeLocation) == 0);
        if (!needsMic && !needsLocation) return;
        service._locationRefused = false;
        service._types = null;
        service.Apply(AppServices.Runtime.Background);
    }

    private bool LocationWanted() =>
        AppServices.Runtime.Config.Settings.AprsEnabled && AndroidLocationSource.Consented(this)
        && AndroidLocationSource.PermissionGranted(this);

    /// <summary>Starts the service if it is not already running (call when <see cref="BackgroundState.Needed"/> turns true).</summary>
    public static void EnsureStarted(Context context)
    {
        if (IsRunning) return;
        try
        {
            context.StartForegroundService(new Intent(context, typeof(NodeForegroundService)).SetAction(ActionStart));
        }
        catch (Exception ex)
        {
            // Android refuses to start a foreground service from the background in some states; the next
            // time the app is opened it is started again.
            global::Android.Util.Log.Warn("NodeX", $"Could not start the background service: {ex.Message}");
        }
    }

    /// <summary>Stops the service and removes its notification.</summary>
    public static void Stop(Context context)
    {
        try
        {
            context.StartService(new Intent(context, typeof(NodeForegroundService)).SetAction(ActionStop));
        }
        catch (Exception)
        {
            context.StopService(new Intent(context, typeof(NodeForegroundService)));
        }
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnCreate()
    {
        base.OnCreate();
        // The service follows the runtime itself, so notification text, service type and locks can change while
        // the app is in the background without any new service start (which Android restricts there).
        _handler = state => SafeApply(state);
        AppServices.Runtime.BackgroundChanged += _handler;

        // Settings saved while linked (the headset-button option) take effect without a relink.
        _configHandler = _ => { if (IsRunning) SafeApply(AppServices.Runtime.Background); };
        AppServices.Runtime.ConfigService.Changed += _configHandler;

        // Resolved local callsign/description refreshes the notification subtext without restarting the service.
        _stationHandler = () => { if (IsRunning) SafeApply(AppServices.Runtime.Background); };
        AppServices.Runtime.LocalStationChanged += _stationHandler;

        // Android Auto connecting or disconnecting changes the audio route and who owns the media buttons.
        _carHandler = () => { if (IsRunning) SafeApply(AppServices.Runtime.Background); };
        CarSession.Changed += _carHandler;
        _current = this;
    }

    private void SafeApply(BackgroundState state)
    {
        try
        {
            Apply(state);
        }
        catch (Exception ex)
        {
            NodeX.Core.Diagnostics.DiagnosticLog.Default.Info("bg", $"background service update failed: {ex.Message}");
        }
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        switch (intent?.Action)
        {
            case ActionStop:
                Shutdown();
                return StartCommandResult.NotSticky;

            case ActionDisconnect:
                _ = AppServices.Runtime.DisconnectAsync();
                break;

            case ActionExit:
                AndroidAppExit.RunFull(this);
                break;

            case ActionAcknowledgeId:
                AppServices.AcknowledgeIdHandler?.Invoke();
                NotifyIdReminder(this, false);
                break;
        }

        if (intent == null)
        {
            // Sticky restart after Android killed the process: nothing has loaded the settings yet, so the runtime
            // looks idle and Apply would stop at once. Show the notification now (the start must become foreground
            // promptly), start the runtime, then apply the real state (2026-11-21 review).
            ForegroundPlaceholder();
            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                try { await AppServices.Runtime.StartAsync(); }
                catch (Exception ex) { global::Android.Util.Log.Warn("NodeX", $"Restart: runtime start failed: {ex.Message}"); }
                Apply(AppServices.Runtime.Background);
            });
            return StartCommandResult.Sticky;
        }

        if (!Apply(AppServices.Runtime.Background, startedForeground: intent.Action == ActionStart))
            return StartCommandResult.NotSticky;
        return StartCommandResult.Sticky;
    }

    /// <summary>
    /// A minimal foreground start, so a start that is about to stop (or is still loading) never breaks Android's rule
    /// that a service started with StartForegroundService must call StartForeground in time.
    /// </summary>
    private void ForegroundPlaceholder()
    {
        try
        {
            EnsureChannel();
            var notification = BuildNotification(AppServices.Runtime.Background);
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
                StartForeground(NotificationId, notification, TypesFor(AppServices.Runtime.Background, false));
            else
                StartForeground(NotificationId, notification);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("NodeX", $"Placeholder foreground start refused: {ex.Message}");
        }
    }

    /// <summary>Shows the right notification and holds the right resources for <paramref name="state"/>. False if the service stopped.</summary>
    private bool Apply(BackgroundState state, bool startedForeground = false)
    {
        lock (_applyLock) return ApplyCore(state, startedForeground);
    }

    private bool ApplyCore(BackgroundState state, bool startedForeground)
    {
        if (!state.Needed)
        {
            // Started with StartForegroundService but no longer needed by the time it ran: become foreground once
            // before stopping, or Android 12+ crashes the app (ForegroundServiceDidNotStartInTimeException).
            if (startedForeground && !IsRunning) ForegroundPlaceholder();
            Shutdown();
            return false;
        }

        EnsureChannel();
        var notification = BuildNotification(state);
        bool micAllowed = CheckSelfPermission(global::Android.Manifest.Permission.RecordAudio) == Permission.Granted;

        // The microphone type is wanted in the car too (the car's Talk button, the wheel button and a Bluetooth PTT
        // button all need it); if Android refuses it the service falls back to listen-only below.
        bool wantMic = micAllowed;
        bool micGranted = false;
        bool car = CarSession.Active;

        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                var types = TypesFor(state, wantMic);
                if (LocationWanted() && !_locationRefused) types |= ForegroundService.TypeLocation;
                if (!AndroidServicePlan.NeedsForegroundStart(IsRunning, _types, (int)types))
                {
                    // Nothing about the service changed, only the text. Do not start it again: from the background
                    // (in a car, screen off) Android 14+ refuses the microphone type on a new start, which would
                    // take the microphone away from a link that already had it.
                    (GetSystemService(NotificationService) as NotificationManager)?.Notify(NotificationId, notification);
                    micGranted = _micGranted;
                }
                else
                {
                    try
                    {
                        StartForeground(NotificationId, notification, types);
                    }
                    catch (Exception ex) when ((types & ForegroundService.TypeLocation) != 0)
                    {
                        // Refused from the background: keep everything else and pause the beacon.
                        NodeX.Core.Diagnostics.DiagnosticLog.Default.Info("aprs",
                            $"Android refused location for the background service; open NodeX to resume the beacon ({ex.Message})");
                        _locationRefused = true;
                        types &= ~ForegroundService.TypeLocation;
                        StartForeground(NotificationId, notification, types);
                    }
                    micGranted = wantMic && state.IsLinked;
                    _types = (int)types;
                }
            }
            else
            {
                StartForeground(NotificationId, notification);
                micGranted = micAllowed;
            }
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("NodeX", $"Foreground start refused: {ex.Message}");

            // From the car with the app in the background, Android 14+ may refuse the microphone type. Keep listening
            // without it and tell the car it cannot talk, rather than losing the link.
            bool retried = false;
            if (wantMic && state.IsLinked && OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                try
                {
                    var fallback = TypesFor(state, false);
                    StartForeground(NotificationId, notification, fallback);
                    // Remembered as "no microphone", so opening NodeX on the phone asks for it again (RetryMicrophone).
                    _types = (int)fallback;
                    retried = true;
                    NodeX.Core.Diagnostics.DiagnosticLog.Default.Info("car",
                        "Android refused the microphone for the background service; listening only until NodeX is opened on the phone");
                }
                catch (Exception ex2)
                {
                    global::Android.Util.Log.Warn("NodeX", $"Foreground start refused again: {ex2.Message}");
                }
            }

            if (!retried)
            {
                CarSession.MicrophoneUsable = false;
                Shutdown();
                return false;
            }
        }
        _micGranted = micGranted;
        CarSession.MicrophoneUsable = micGranted;

        _keeper ??= new AndroidBackgroundKeeper(this);
        if (state.IsLinked && !_wasLinked)
        {
            _wasLinked = true;
            if (!car && AppServices.Runtime.Config.Settings.DefaultToSpeaker && !AndroidAudioRoute.SpeakerActive)
                AndroidAudioRoute.SetSpeaker(this, true);
        }
        else if (!state.IsLinked)
        {
            _wasLinked = false;
        }

        var plan = AndroidServicePlan.Create(state, (int)global::Android.OS.Build.VERSION.SdkInt,
            micAllowed, car, AndroidAudioRoute.SpeakerActive, AppServices.Runtime.Config.Settings.MediaKeyPtt);
        if (plan.HoldLocks)
        {
            RegistrationAlarm.Cancel(this);     // the wake lock keeps the registration timer running
            _keeper.Acquire();
            if (plan.CarAudio)
            {
                // In a car the link plays as ordinary media: a car's hands-free link must not switch the phone into
                // call-style audio (the car then treats it as a phone call and its media buttons stop working).
                // This also covers a link that was started on the phone before the car connected.
                _keeper.StopBluetoothSco();
                if (!_carMode) AndroidAudioRoute.EnterCar(this);
            }
            else
            {
                if (_carMode) AndroidAudioRoute.LeaveCar(this);
                // No-op when no Bluetooth headset is connected. Apply runs again on every change (another node
                // linked, a settings save, a notification refresh), so it must not undo a loudspeaker choice:
                // starting SCO puts the phone back in communication mode and moves the audio to the headset.
                // Switching back to Phone picks the headset itself (AndroidAudioRoute.SetSpeaker).
                if (plan.BluetoothSco) _keeper.StartBluetoothSco();
                else _keeper.StopBluetoothSco();
            }
            _carMode = car;
        }
        else
        {
            // Idle: no reason to hold the CPU or Wi-Fi awake, but then the registration timer stops while the phone
            // sleeps, so a periodic alarm wakes it briefly to re-register.
            _wasLinked = false;
            _keeper.StopBluetoothSco();
            _keeper.Release();
            RegistrationAlarm.Schedule(this);
            AndroidAudioRoute.Reset(this);   // loudspeaker choice only lasts while linked
            _carMode = false;
        }

        // A headset's Play/Pause button as push-to-talk, only while linked, only if the user turned it on, never in the car.
        try
        {
            _headset ??= new AndroidHeadsetPtt(this);
            _headset.Update(plan.HeadsetKeys);
        }
        catch (Exception ex)
        {
            NodeX.Core.Diagnostics.DiagnosticLog.Default.Info("headset", $"headset PTT setup failed: {ex.Message}");
        }

        // "Hear nodes over the car radio": the option is read here (settings saves re-run Apply); the ducker only acts
        // while it applies (in a car, while the car plays something else).
        CarSession.RadioMixEnabled = AppServices.Runtime.Config.Settings.CarRadioMix;
        // Battery (2026-11-21 review): the ducker's 100 ms timer and per-frame analysis only run while ducking could
        // apply at all (linked, option on, in a car). Apply re-runs on car connect/disconnect and settings saves.
        if (state.IsLinked && CarSession.RadioMixEnabled && CarSession.Active)
        {
            _ducker ??= new AndroidRadioDucker(this);
        }
        else if (_ducker != null)
        {
            _ducker.Dispose();   // releases any focus it still holds
            _ducker = null;
        }

        IsRunning = true;
        return true;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("android30.0")]
    private static ForegroundService TypesFor(BackgroundState state, bool includeMic)
    {
        var kinds = AndroidServicePlan.Create(state, (int)global::Android.OS.Build.VERSION.SdkInt,
            includeMic, false, false, false).Kinds;
        var types = (ForegroundService)0;
        if (kinds.HasFlag(BackgroundServiceKinds.MediaPlayback)) types |= ForegroundService.TypeMediaPlayback;
        if (kinds.HasFlag(BackgroundServiceKinds.ConnectedDevice)) types |= ForegroundService.TypeConnectedDevice;
        if (kinds.HasFlag(BackgroundServiceKinds.Microphone)) types |= ForegroundService.TypeMicrophone;
        if (kinds.HasFlag(BackgroundServiceKinds.SpecialUse) && OperatingSystem.IsAndroidVersionAtLeast(34)) types |= ForegroundService.TypeSpecialUse;
        return types;
    }

    public override void OnTaskRemoved(Intent? rootIntent)
    {
        // Swiping the app out of Recents is a deliberate "close it": unkey, hang up, stop registering, end the
        // process. (Back only hides the app and does not come here.)
        AndroidAppExit.RunFull(this);
        base.OnTaskRemoved(rootIntent);
    }

    public override void OnDestroy()
    {
        if (_handler != null) AppServices.Runtime.BackgroundChanged -= _handler;
        _handler = null;
        if (_configHandler != null) AppServices.Runtime.ConfigService.Changed -= _configHandler;
        _configHandler = null;
        if (_stationHandler != null) AppServices.Runtime.LocalStationChanged -= _stationHandler;
        _stationHandler = null;
        if (_carHandler != null) CarSession.Changed -= _carHandler;
        _carHandler = null;
        if (_current == this) _current = null;
        Teardown();
        base.OnDestroy();
    }

    private void Shutdown()
    {
        lock (_applyLock)
        {
            Teardown();
            StopForeground(StopForegroundFlags.Remove);
            StopSelf();
        }
    }

    private void Teardown()
    {
        lock (_applyLock) TeardownCore();
    }

    private void TeardownCore()
    {
        RegistrationAlarm.Cancel(this);
        _headset?.Dispose();
        _headset = null;
        _ducker?.Dispose();
        _ducker = null;
        _keeper?.Dispose();
        _keeper = null;
        _types = null;
        _micGranted = false;
        _carMode = false;
        _wasLinked = false;
        IsRunning = false;
    }

    private void EnsureChannel()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26)) return;
        if (GetSystemService(NotificationService) is not NotificationManager nm) return;
        if (nm.GetNotificationChannel(ChannelId) != null) return;

        var channel = new NotificationChannel(ChannelId, "NodeX status", NotificationImportance.Low)
        {
            Description = "Shown while NodeX is running: registered and ready, or linked to a node."
        };
        channel.SetShowBadge(false);
        nm.CreateNotificationChannel(channel);
    }

    // Cuts a long list of linked nodes short with "…", at a comma where there is one.
    private static string OneLine(string text)
    {
        const int Max = 38;
        if (text.Length <= Max) return text;
        int comma = text.LastIndexOf(',', Max);
        return text[..(comma > 0 ? comma + 1 : Max)].TrimEnd() + " …";
    }

    private Notification BuildNotification(BackgroundState state)
    {
        var open = PackageManager?.GetLaunchIntentForPackage(PackageName!);
        var pending = PendingIntent.GetActivity(this, 0, open,
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        // While sharing, the status is kept to one line so the APRS notice always shows under it.
        string text = LocationWanted() ? $"{OneLine(state.Summary)}\nSharing position on APRS" : state.Summary;
        var builder = new NotificationCompat.Builder(this, ChannelId)
            .SetContentTitle(state.IsLinked ? "NodeX connected" : "NodeX is running")!
            .SetContentText(text)!
            .SetStyle(new NotificationCompat.BigTextStyle().BigText(text))!
            .SetSmallIcon(Resource.Drawable.ic_stat_nodex)!
            .SetOngoing(true)!
            .SetCategory(Notification.CategoryService)!
            .SetContentIntent(pending)!;

        if (!string.IsNullOrWhiteSpace(AppServices.Runtime.Config.Settings.NodeNumber))
            builder.SetSubText($"Station: {AppServices.Runtime.LocalStationDisplay}");

        if (state.IsLinked)
        {
            builder.AddAction(global::Android.Resource.Drawable.IcMenuCloseClearCancel, "Disconnect",
                ServiceAction(1, ActionDisconnect));
        }

        builder.AddAction(global::Android.Resource.Drawable.IcMenuCloseClearCancel, "Exit NodeX",
            ServiceAction(2, ActionExit));

        return builder.Build()!;
    }

    /// <summary>Posts or dismisses a background notification when the optional station-ID reminder becomes due.</summary>
    public static void NotifyIdReminder(Context context, bool due)
    {
        if (context.GetSystemService(NotificationService) is not NotificationManager nm) return;
        if (!due)
        {
            nm.Cancel(IdReminderNotificationId);
            return;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(33)
            && context.CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != Permission.Granted)
        {
            return;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(26) && nm.GetNotificationChannel(IdReminderChannelId) == null)
        {
            var ch = new NotificationChannel(IdReminderChannelId, "Station ID reminder", NotificationImportance.Default)
            {
                Description = "Reminds you to identify with your station callsign after transmitting."
            };
            nm.CreateNotificationChannel(ch);
        }

        var open = context.PackageManager?.GetLaunchIntentForPackage(context.PackageName!);
        var pendingOpen = PendingIntent.GetActivity(context, 10, open,
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        var ackIntent = new Intent(context, typeof(NodeForegroundService)).SetAction(ActionAcknowledgeId);
        var pendingAck = PendingIntent.GetService(context, 11, ackIntent,
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        string? callsign = AppServices.Runtime.LocalStation?.Callsign?.Trim();
        string idText = !string.IsNullOrEmpty(callsign)
            ? $"Say your callsign ({callsign}) on the air."
            : "Say your station callsign on the air.";

        var n = new NotificationCompat.Builder(context, IdReminderChannelId)
            .SetContentTitle("Time to identify")!
            .SetContentText(idText)!
            .SetSmallIcon(Resource.Drawable.ic_stat_nodex)!
            .SetAutoCancel(true)!
            .SetCategory(Notification.CategoryReminder)!
            .SetContentIntent(pendingOpen)!
            .AddAction(0, "I've identified", pendingAck)!
            .Build()!;

        nm.Notify(IdReminderNotificationId, n);
    }

    private PendingIntent? ServiceAction(int requestCode, string action) =>
        PendingIntent.GetService(this, requestCode,
            new Intent(this, typeof(NodeForegroundService)).SetAction(action),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
}
