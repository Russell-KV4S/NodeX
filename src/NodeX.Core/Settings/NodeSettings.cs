namespace NodeX.Core.Settings;

/// <summary>
/// Non-secret user configuration, persisted as JSON. The node password is deliberately NOT part of
/// this type: it lives in an <see cref="ISecretStore"/> (OS-protected storage).
/// </summary>
public sealed record NodeSettings
{
    /// <summary>App appearance: System (default, follows OS dark/light), Dark, Light, HighContrast, Amoled, Nord, Terminal, or Sepia.</summary>
    public string Theme { get; init; } = AppThemes.System;

    /// <summary>Text size multiplier, from 1.0 through 1.5.</summary>
    public double TextScale { get; init; } = 1.0;

    /// <summary>The user's own colours, per theme (see <see cref="ThemeColorSlots"/>).</summary>
    public Dictionary<string, string> ThemeColors { get; init; } = [];

    /// <summary>Colour of favourite buttons (see <see cref="FavoriteColors"/>).</summary>
    public string FavoriteColor { get; init; } = FavoriteColors.Theme;

    /// <summary>Colour of a favourite whose node is in use.</summary>
    public string FavoriteActiveColor { get; init; } = FavoriteColors.DefaultActive;

    /// <summary>Your AllStarLink node number (from the allstarlink.org portal).</summary>
    public string NodeNumber { get; init; } = "";

    /// <summary>Legacy single default node pre-filled in the connect box (kept for backward compatibility; see <see cref="AutoConnectNodes"/>).</summary>
    public string DefaultTargetNode { get; init; } = "";

    /// <summary>
    /// Nodes (public numbers or private <c>node@host[:port]</c> addresses, up to <see cref="NodeRuntime.MaxLinks"/>)
    /// that NodeX connects to automatically on startup once registration succeeds.
    /// </summary>
    public List<string> AutoConnectNodes { get; init; } = [];

    /// <summary>
    /// Returns the active startup auto-connect list, falling back to legacy <see cref="DefaultTargetNode"/> only when
    /// <see cref="AutoConnectNodes"/> has not been populated.
    /// </summary>
    public IReadOnlyList<string> GetEffectiveAutoConnectNodes()
    {
        if (AutoConnectNodes is { Count: > 0 }) return AutoConnectNodes;
        return !string.IsNullOrWhiteSpace(DefaultTargetNode) ? [DefaultTargetNode.Trim()] : [];
    }

    /// <summary>Quick-connect node numbers.</summary>
    public List<string> FavoriteNodes { get; init; } = [];

    /// <summary>Friendly names for favourites, keyed by node number (e.g. "27339" → "East Coast Reflector").</summary>
    public Dictionary<string, string> FavoriteLabels { get; init; } = [];

    /// <summary>
    /// Manually addressed (private) nodes outside the public AllStarLink directory. Shown alongside favourites
    /// and in the car browse tree, marked as private. Holds no secrets.
    /// </summary>
    public List<PrivateNodeEntry> PrivateNodes { get; init; } = [];

    /// <summary>Registry endpoint; change only for a test registry.</summary>
    public string RegistrationUrl { get; init; } = AslRegistrationService.DefaultRegistrationUrl;

    /// <summary>IAX2 port advertised to the registry.</summary>
    public int IaxPort { get; init; } = Iax2Protocol.DefaultPort;

    /// <summary>Register with AllStarLink automatically when the app starts.</summary>
    public bool RegisterOnStartup { get; init; } = true;

    /// <summary>
    /// Register over IAX2 (UDP) from the same socket the calls use, instead of over HTTPS. On by default: AllStar
    /// nodes refuse a link that comes from a different IP than the node registered from, and on carrier NAT an HTTPS
    /// registration and a UDP call can leave through different public addresses (field report 2026-11-19). Falls
    /// back to HTTPS by itself if the registry does not answer IAX2 on this network. Replaces the old experimental
    /// <c>UdpRegistration</c> setting (which ran a second registration from a separate socket).
    /// </summary>
    public bool IaxRegistration { get; init; } = true;

    /// <summary>Re-dial automatically when an established link is lost or the network changes.</summary>
    public bool AutoReconnect { get; init; } = true;

    /// <summary>Microphone chosen in the desktop device picker (saved by device name, since indexes shift); null = system default. Ignored on Android/iOS.</summary>
    public string? InputDeviceId { get; init; }

    /// <summary>Speaker chosen in the desktop device picker (saved by device name); null = system default. Ignored on Android/iOS.</summary>
    public string? OutputDeviceId { get; init; }

    /// <summary>
    /// Android: start each link on the loudspeaker instead of the phone earpiece. The Speaker/Phone button on the
    /// main screen can still switch it while linked.
    /// </summary>
    public bool DefaultToSpeaker { get; init; }

    /// <summary>Microphone gain, 1.0 = unity.</summary>
    public float MicGain { get; init; } = 1.0f;

    /// <summary>
    /// Clean up the transmitted voice: high-pass filter, automatic gain towards a radio-friendly level and a
    /// soft limiter. Turn off to send the microphone exactly as it is (then <see cref="MicGain"/> is the only control).
    /// </summary>
    public bool MicProcessing { get; init; } = true;

    /// <summary>
    /// Automatic transmit level (the <b>Auto</b> button beside the TX slider). Applies only while
    /// <see cref="MicProcessing"/> is on; turning it off keeps the high-pass filter and soft limiter.
    /// </summary>
    public bool TxAutoLevel { get; init; } = true;

    /// <summary>
    /// Transmit microphone noise reduction mode (<see cref="Audio.MicNoiseReductionMode.Off"/>,
    /// <see cref="Audio.MicNoiseReductionMode.Standard"/>, or <see cref="Audio.MicNoiseReductionMode.Strong"/>).
    /// </summary>
    public Audio.MicNoiseReductionMode MicNoiseReduction { get; init; } = Audio.MicNoiseReductionMode.Standard;

    /// <summary>
    /// Android Auto: opt in to <see cref="Audio.MicNoiseReductionMode.Strong"/> while connected to a car
    /// (unless <see cref="MicNoiseReduction"/> is explicitly <see cref="Audio.MicNoiseReductionMode.Off"/>).
    /// </summary>
    public bool StrongNoiseReductionInCar { get; init; }

    /// <summary>Receive (speaker) audio gain, 1.0 = unity.</summary>
    public float RxGain { get; init; } = 1.0f;

    /// <summary>Automatically level incoming voices (boost quiet stations and tame loud ones) before playback.</summary>
    public bool RxAutoLevel { get; init; }

    /// <summary>Android: apply extra native speaker boost (<c>LoudnessEnhancer</c>) on active playback tracks.</summary>
    public bool RxLoudnessBoost { get; init; }

    /// <summary>Transmit time-out timer in seconds.</summary>
    public int TimeOutTimerSeconds { get; init; } = 180;

    /// <summary>Toggle PTT (tap to start, tap again to stop) instead of press-and-hold.</summary>
    public bool TogglePtt { get; init; }

    /// <summary>
    /// Key code of a phone button (volume key, headset button...) used as push-to-talk; 0 = none. It follows
    /// <see cref="TogglePtt"/>: hold-to-talk, or tap once to start and again to stop.
    /// </summary>
    public int HardwarePttKey { get; init; }

    /// <summary>
    /// Android: the Play/Pause button on a Bluetooth headset or earbuds acts as push-to-talk while linked (press to
    /// talk, press again to stop), even with the screen off. Off by default because it takes over that button and a stray
    /// press would go on air.
    /// </summary>
    public bool MediaKeyPtt { get; init; }

    /// <summary>
    /// Android Auto: while the car is playing something else (its own FM/AM/satellite radio or another app), node
    /// audio is played the way navigation prompts are, so the car lowers the radio while a node talks. Off by default
    /// (owner request 2026-11-20). See <see cref="CarRadioMix"/>.
    /// </summary>
    public bool CarRadioMix { get; init; }

    // ----- BLE PTT button (learned in Settings; empty address = none) -----

    /// <summary>Bluetooth address of the BLE PTT button.</summary>
    public string BlePttAddress { get; init; } = "";

    /// <summary>Display name of the BLE PTT button.</summary>
    public string BlePttName { get; init; } = "";

    /// <summary>UUID of the characteristic the button notifies on.</summary>
    public string BlePttCharacteristic { get; init; } = "";

    /// <summary>Learned "pressed" packet as hex.</summary>
    public string BlePttPress { get; init; } = "";

    /// <summary>Learned "released" packet as hex; empty for a press-only button.</summary>
    public string BlePttRelease { get; init; } = "";

    /// <summary>The learned BLE PTT button, or null when none is set up.</summary>
    public BlePttProfile? GetBlePttProfile() =>
        BlePttAddress.Length > 0 && BlePttCharacteristic.Length > 0 && BlePttPress.Length > 0
            ? new BlePttProfile(BlePttAddress, BlePttName, BlePttCharacteristic, BlePttPress, BlePttRelease)
            : null;

    /// <summary>
    /// Android Auto: show a Talk button on the car's now-playing screen that keys the transmit node (tap to talk, tap
    /// again to stop). Off by default; nothing in the car can transmit unless this is on.
    /// </summary>
    public bool CarPtt { get => _carPtt && BuildFlavor.CarTalkAllowed; init => _carPtt = value; }
    private readonly bool _carPtt;

    /// <summary>
    /// Android Auto, only with <see cref="CarPtt"/>: which steering-wheel button (Next or Back/Previous) toggles talk
    /// instead of skipping favourites; the other one still skips. Off by default because a stray press would go on air.
    /// </summary>
    public CarWheelTalk CarPttWheel { get => BuildFlavor.CarTalkAllowed ? _carPttWheel : CarWheelTalk.Off; init => _carPttWheel = value; }
    private readonly CarWheelTalk _carPttWheel;

    /// <summary>
    /// Show a reminder to identify (by voice) while linked. Off by default. Nothing is ever transmitted
    /// automatically; the reminder only prompts the user.
    /// </summary>
    public bool IdReminderEnabled { get; init; }

    /// <summary>Minutes after the user starts transmitting before the ID reminder appears.</summary>
    public int IdReminderMinutes { get; init; } = 10;

    /// <summary>
    /// Save received and transmitted audio overs locally as WAV clips for Zello-style replay. Stored only on this device.
    /// </summary>
    public bool SaveAudioHistory { get; init; } = true;

    /// <summary>Maximum number of saved audio clips kept on disk (oldest are pruned automatically).</summary>
    public int AudioHistoryMaxClips { get; init; } = Audio.AudioHistoryStore.DefaultMaxClips;

    /// <summary>
    /// Order linked nodes dynamically with the most recently active (unmuted RX or local TX) node at the top and
    /// oldest / not-yet-heard nodes at the bottom. Turn off to keep nodes in their fixed connect order.
    /// </summary>
    public bool SortLinksByActivity { get; init; } = true;

    /// <summary>
    /// Optional 8-character Google Cast Custom Web Receiver App ID for showing the full NodeX TV dashboard + audio.
    /// Leave blank to use Chromecast's built-in Default Media Receiver (<c>CC1AD845</c>) fallback.
    /// </summary>
    public string CastAppId { get; init; } = "";

    /// <summary>
    /// Mute this device's local speaker while casting audio to a Chromecast so there is no acoustic echo
    /// (local microphone/PTT still works normally).
    /// </summary>
    public bool CastMuteLocalSpeaker { get; init; } = true;

    // ----- APRS position beacon (§4.12); the passcode is a secret and is not here -----

    public const int AprsMinIntervalMinutes = 5;
    public const int AprsMaxIntervalMinutes = 60;
    public const string AprsDefaultServer = "rotate.aprs2.net:14580";

    /// <summary>Post this device's position to APRS-IS. Off by default.</summary>
    public bool AprsEnabled { get; init; }

    public string AprsCallsign { get; init; } = "";

    public int AprsIntervalMinutes { get; init; } = 10;

    public Aprs.AprsSymbol AprsSymbol { get; init; } = Aprs.AprsSymbol.Person;

    /// <summary>Blank sends "NodeX node &lt;number&gt;".</summary>
    public string AprsComment { get; init; } = "";

    /// <summary>Adds "NodeX listening ASL-&lt;node&gt;" for the public node being transmitted to.</summary>
    public bool AprsAddLinkedNode { get; init; }

    public string AprsServer { get; init; } = AprsDefaultServer;

    /// <summary>
    /// Write per-step timings and protocol state to the troubleshooting log file (in addition to the normal event
    /// lines, which are always logged). Off by default because it is chatty; turn on to chase a problem, then send the log.
    /// </summary>
    public bool DetailedLogging { get; init; }
}
