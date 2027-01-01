using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NodeX.Core;
using NodeX.Core.Audio;
using NodeX.Core.Settings;

namespace NodeX.UI.ViewModels;

/// <summary>
/// Station settings screen: node number, node password (kept in OS-protected storage), callsign,
/// favourites, PTT behaviour and a "test registration" action.
/// </summary>
public partial class SettingsViewModel : ViewModelBase
{
    /// <summary>"Version 1.11", shown at the top of Settings so a tester can tell which build they are running.</summary>
    public string VersionText => AppServices.VersionText;
    public AppUpdateViewModel Updates => AppServices.Updates;

    private readonly NodeConfigService _config;
    private readonly Func<AslRegistrationConfig, AslRegistrationService> _registrationFactory;

    public SettingsViewModel(
        NodeConfigService config,
        Func<AslRegistrationConfig, AslRegistrationService>? registrationFactory = null)
    {
        _config = config;
        _registrationFactory = registrationFactory ?? (c => new AslRegistrationService(c));
    }

    // ----- station -----

    private StationMetadata? _localStation;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLocalStationSummary), nameof(LocalStationSummary))]
    public partial string NodeNumber { get; set; } = "";

    public bool HasLocalStationSummary =>
        _localStation != null
        && string.Equals((_localStation.NodeNumber ?? "").Trim(), (NodeNumber ?? "").Trim(), StringComparison.Ordinal)
        && (!string.IsNullOrWhiteSpace(_localStation.Callsign) || !string.IsNullOrWhiteSpace(_localStation.Description));

    public string LocalStationSummary =>
        HasLocalStationSummary ? $"Station: {StationMetadata.FormatDisplay(NodeNumber, _localStation)}" : "";

    public void SetLocalStation(StationMetadata? station)
    {
        if (Equals(_localStation, station)) return;
        _localStation = station;
        OnPropertyChanged(nameof(HasLocalStationSummary));
        OnPropertyChanged(nameof(LocalStationSummary));
    }

    [ObservableProperty]
    public partial string Password { get; set; } = "";

    [ObservableProperty]
    public partial bool ShowPassword { get; set; }


    // ----- connecting -----

    /// <summary>Up to 8 public or private nodes to connect automatically on startup after registration succeeds.</summary>
    [ObservableProperty]
    public partial string AutoConnectText { get; set; } = "";

    /// <summary>Quick-connect nodes, separated by commas, spaces or new lines.</summary>
    [ObservableProperty]
    public partial string FavoritesText { get; set; } = "";

    [ObservableProperty]
    public partial bool RegisterOnStartup { get; set; } = true;

    [ObservableProperty]
    public partial bool AutoReconnect { get; set; } = true;

    // ----- audio history / replay -----

    [ObservableProperty]
    public partial bool SaveAudioHistory { get; set; } = true;

    /// <summary>0 = 25 clips, 1 = 50 clips (default), 2 = 100 clips, 3 = 200 clips.</summary>
    [ObservableProperty]
    public partial int AudioHistoryLimitIndex { get; set; } = 1;

    private static readonly int[] AudioHistoryLimits = [25, 50, 100, 200];

    public string AudioHistoryUsageText
    {
        get
        {
            var store = AppServices.AudioHistory;
            int count = store.Clips.Count;
            string used = NodeX.Core.Audio.AudioHistoryStore.FormatBytes(store.TotalSizeBytes);
            return count switch
            {
                0 => "Currently using 0 B (no clips saved yet).",
                1 => $"Currently using {used} across 1 clip.",
                _ => $"Currently using {used} across {count} clips."
            };
        }
    }

    // ----- PTT & audio -----

    [ObservableProperty]
    public partial bool TogglePtt { get; set; }

    [ObservableProperty]
    public partial bool DefaultToSpeaker { get; set; }

    /// <summary>Android: a Bluetooth headset's Play/Pause button is push-to-talk while linked (off by default).</summary>
    [ObservableProperty]
    public partial bool MediaKeyPtt { get; set; }

    /// <summary>Android Auto: hear nodes over the car radio, mixed like navigation prompts (off by default).</summary>
    [ObservableProperty]
    public partial bool CarRadioMix { get; set; }

    /// <summary>Android Auto: a Talk button on the car screen (off by default).</summary>
    [ObservableProperty]
    public partial bool CarPtt { get; set; }

    [ObservableProperty]
    public partial string CastAppId { get; set; } = "";

    [ObservableProperty]
    public partial bool CastMuteLocalSpeaker { get; set; } = true;

    /// <summary>Android Auto: which steering-wheel button talks. 0 = none (default), 1 = Next, 2 = Back. A ComboBox index.</summary>
    [ObservableProperty]
    public partial int CarWheelIndex { get; set; }

    /// <summary>The phone/speaker choice only exists where the platform can switch the audio route (Android).</summary>
    public bool AudioRouteSupported => AppServices.SpeakerphoneSetter != null;

    // ----- hardware PTT button (a phone key) -----

    public bool HardwareKeysSupported => AppServices.HardwareKeysSupported;

    /// <summary>Desktop: a keyboard key or a USB pedal/button that types a key can be the push-to-talk key.</summary>
    public bool DesktopKeyPttSupported => AppServices.DesktopKeyPtt;

    /// <summary>The Android Auto Talk options exist only on Android and only in the full (non-Play) edition.</summary>
    public bool CarTalkSupported => AppServices.HardwareKeysSupported && NodeX.Core.BuildFlavor.CarTalkAllowed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HardwareKeyText), nameof(HasHardwareKey))]
    public partial int HardwarePttKey { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HardwareKeyText))]
    public partial bool IsLearningKey { get; set; }

    public bool HasHardwareKey => HardwarePttKey != 0;

    public string HardwareKeyText => IsLearningKey
        ? "Press the button you want to use…"
        : AppServices.NameKey(HardwarePttKey);

    [RelayCommand]
    private void LearnHardwareKey()
    {
        var mapper = AppServices.HardwarePtt;
        mapper.KeyLearned -= OnKeyLearned;
        mapper.LearningChanged -= OnLearningChanged;
        mapper.KeyLearned += OnKeyLearned;
        mapper.LearningChanged += OnLearningChanged;
        mapper.BeginLearn();
    }

    [RelayCommand]
    private void ClearHardwareKey()
    {
        AppServices.HardwarePtt.CancelLearn();
        HardwarePttKey = 0;
    }

    /// <summary>The key number typed into "Or enter its key number" (Android).</summary>
    [ObservableProperty]
    public partial string ManualKeyCode { get; set; } = "";

    /// <summary>Why the typed key number was refused; empty when fine.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasManualKeyError))]
    public partial string ManualKeyError { get; set; } = "";

    public bool HasManualKeyError => ManualKeyError.Length > 0;

    [RelayCommand]
    private void SetManualKey()
    {
        string? error = NodeX.Core.HardwarePttMapper.ParseManualAndroidKey(ManualKeyCode, out int code);
        ManualKeyError = error ?? "";
        if (error != null) return;
        AppServices.HardwarePtt.CancelLearn();
        HardwarePttKey = code;
        ManualKeyCode = "";
        NodeX.Core.Diagnostics.DiagnosticLog.Default.Info("ptt", $"phone PTT key typed in by hand: {code}");
    }

    private void OnKeyLearned(int code) => Dispatcher.UIThread.Post(() => HardwarePttKey = code);

    private void OnLearningChanged() => Dispatcher.UIThread.Post(() => IsLearningKey = AppServices.HardwarePtt.IsLearning);

    // ----- BLE PTT button (Bluetooth push-to-talk device) -----

    /// <summary>True where the head has Bluetooth LE access (mobile and supported desktops), so Settings offers the button setup.</summary>
    public bool BleSupported => AppServices.BlePtt.IsSupported;

    private BlePttProfile? _blePttProfile;

    public ObservableCollection<BleDeviceInfo> BleDevices { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanLearnBle))]
    public partial BleDeviceInfo? SelectedBleDevice { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BleSummaryText), nameof(HasBleButton))]
    public partial string BleButtonName { get; set; } = "";

    [ObservableProperty]
    public partial bool IsBleScanning { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanLearnBle), nameof(BleSummaryText))]
    public partial bool IsBleLearning { get; set; }

    [ObservableProperty]
    public partial string BleLearnText { get; set; } = "";

    public bool HasBleButton => _blePttProfile != null;

    public bool HasBleDevices => BleDevices.Count > 0;

    public bool CanLearnBle => SelectedBleDevice != null && !IsBleLearning;

    public string BleSummaryText => IsBleLearning ? "Setting up…"
        : _blePttProfile == null ? "No Bluetooth button set up"
        : $"Button: {(string.IsNullOrWhiteSpace(_blePttProfile.DeviceName) ? _blePttProfile.DeviceAddress : _blePttProfile.DeviceName)}";

    private bool _bleEventsHooked;

    private void HookBleEvents()
    {
        if (_bleEventsHooked) return;
        _bleEventsHooked = true;
        var ble = AppServices.BlePtt;
        ble.DeviceFound += d => Dispatcher.UIThread.Post(() =>
        {
            int i = BleDevices.ToList().FindIndex(x => string.Equals(x.Address, d.Address, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) BleDevices[i] = d; else BleDevices.Add(d);
            OnPropertyChanged(nameof(HasBleDevices));
        });
        ble.LearnChanged += () => Dispatcher.UIThread.Post(OnBleLearnChanged);
    }

    private void OnBleLearnChanged()
    {
        var learner = AppServices.BlePtt.Learner;
        BleLearnText = learner.Message;
        IsBleLearning = learner.Step is BleLearnStep.Connecting or BleLearnStep.WaitPress or BleLearnStep.WaitRelease;
        if (learner.Step == BleLearnStep.Done && learner.Result is { } profile)
        {
            _blePttProfile = profile;
            BleButtonName = profile.DeviceName;
            OnPropertyChanged(nameof(HasBleButton));
            OnPropertyChanged(nameof(BleSummaryText));
        }
    }

    [RelayCommand]
    private async Task ScanBleAsync()
    {
        HookBleEvents();
        BleDevices.Clear();
        OnPropertyChanged(nameof(HasBleDevices));
        SelectedBleDevice = null;
        IsBleScanning = true;
        BleLearnText = "Looking for Bluetooth devices. Turn your PTT button on (and put it in pairing mode if it has one)…";
        try
        {
            await AppServices.BlePtt.StartScanningAsync();
            await Task.Delay(TimeSpan.FromSeconds(12));
            await AppServices.BlePtt.StopScanAsync();
            BleLearnText = BleDevices.Count == 0
                ? "No devices found. Check the button is on, Bluetooth is on, and NodeX has the Bluetooth permission, then scan again."
                : "Pick your button, then press “Set up button”.";
        }
        catch (Exception ex)
        {
            BleLearnText = $"Could not scan: {ex.Message}";
        }
        finally
        {
            IsBleScanning = false;
        }
    }

    [RelayCommand]
    private async Task LearnBleAsync()
    {
        if (SelectedBleDevice is not { } device) return;
        HookBleEvents();
        await AppServices.BlePtt.BeginLearnAsync(device);
    }

    [RelayCommand]
    private void ForgetBle()
    {
        AppServices.BlePtt.CancelLearn();
        _blePttProfile = null;
        BleButtonName = "";
        BleLearnText = "";
        OnPropertyChanged(nameof(HasBleButton));
        OnPropertyChanged(nameof(BleSummaryText));
    }

    [ObservableProperty]
    public partial string TimeOutSecondsText { get; set; } = "180";

    [ObservableProperty]
    public partial double MicGain { get; set; } = 1.0;

    [ObservableProperty]
    public partial bool MicProcessing { get; set; } = true;

    [ObservableProperty]
    public partial bool TxAutoLevel { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAutoStrongInCar))]
    public partial int MicNoiseReductionIndex { get; set; } = (int)NodeX.Core.Audio.MicNoiseReductionMode.Standard;

    [ObservableProperty]
    public partial bool StrongNoiseReductionInCar { get; set; }

    /// <summary>False when noise reduction is explicitly Off (car auto-upgrade never overrides Off).</summary>
    public bool CanAutoStrongInCar => MicNoiseReductionIndex != (int)NodeX.Core.Audio.MicNoiseReductionMode.Off;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RxGainLabel))]
    public partial double RxGain { get; set; } = 1.0;

    public string RxGainLabel => RxAudioProcessor.FormatGainWithDb((float)RxGain);

    [ObservableProperty]
    public partial bool RxAutoLevel { get; set; }

    [ObservableProperty]
    public partial bool RxLoudnessBoost { get; set; }

    /// <summary>True on Android where native extra speaker boost (<c>LoudnessEnhancer</c>) is available.</summary>
    public bool RxLoudnessBoostSupported => AppServices.RxLoudnessBoostSupported;

    // ----- echo test (local only: never transmits) -----

    private bool _echoHooked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EchoTestButtonText))]
    public partial bool IsEchoTestRunning { get; set; }

    [ObservableProperty]
    public partial string EchoTestStatus { get; set; } = "";

    [ObservableProperty]
    public partial double EchoTestLevel { get; set; }

    public string EchoTestButtonText => IsEchoTestRunning ? "Stop" : "Start echo test";

    /// <summary>The audio settings on screen (saved or not), so a change can be heard before it is saved.</summary>
    public NodeX.Core.Audio.EchoTestSettings CurrentEchoSettings() => new(
        MicGain: (float)MicGain,
        MicProcessing: MicProcessing,
        TxAutoLevel: TxAutoLevel,
        NoiseReduction: NodeX.Core.Audio.MicNoiseReductionPolicy.Sanitize((NodeX.Core.Audio.MicNoiseReductionMode)MicNoiseReductionIndex),
        RxGain: (float)RxGain,
        RxAutoLevel: RxAutoLevel);

    [RelayCommand]
    private async Task ToggleEchoTestAsync()
    {
        var echo = AppServices.EchoTest;
        if (!_echoHooked)
        {
            echo.StateChanged += OnEchoTestChanged;
            _echoHooked = true;
        }

        if (echo.IsRunning)
        {
            await echo.StopAsync();
            return;
        }

        if (AppServices.IsInitialized && AppServices.Runtime.Transmit.Block == NodeX.Core.TransmitBlock.MicrophoneDenied)
        {
            EchoTestStatus = "NodeX isn't allowed to use the microphone. Allow it, then try again.";
            AppServices.MicrophonePermissionRequester?.Invoke();
            return;
        }

        echo.Start(CurrentEchoSettings());
        OnEchoTestChanged();
    }

    /// <summary>Stops a running echo test (Settings closing).</summary>
    public void StopEchoTest()
    {
        if (_echoHooked && AppServices.EchoTest.IsRunning) _ = AppServices.EchoTest.StopAsync();
    }

    private void OnEchoTestChanged() => Dispatcher.UIThread.Post(() =>
    {
        var echo = AppServices.EchoTest;
        IsEchoTestRunning = echo.IsRunning;
        EchoTestLevel = echo.State is NodeX.Core.Audio.EchoTestState.Listening or NodeX.Core.Audio.EchoTestState.Recording
            ? echo.InputLevel : 0;
        EchoTestStatus = echo.State switch
        {
            NodeX.Core.Audio.EchoTestState.Listening => "Listening… say something.",
            NodeX.Core.Audio.EchoTestState.Recording => "Recording… stop talking to hear it back.",
            NodeX.Core.Audio.EchoTestState.PlayingBack => $"Playing back ({echo.LastRecordingLength.TotalSeconds:0.0} s)…",
            _ => echo.LastMessage.Length > 0 ? echo.LastMessage
                 : echo.LastRecordingLength > TimeSpan.Zero ? "Done. Change a setting and try again to compare." : ""
        };
    });

    // ----- microphone / speaker choice (desktop) -----

    /// <summary>Pickers exist only where the head can enumerate devices (desktop).</summary>
    public bool AudioDevicesSupported => AppServices.AudioDeviceLister != null;

    public ObservableCollection<AudioDeviceOption> InputDevices { get; } = [];
    public ObservableCollection<AudioDeviceOption> OutputDevices { get; } = [];

    [ObservableProperty]
    public partial AudioDeviceOption? SelectedInputDevice { get; set; }

    [ObservableProperty]
    public partial AudioDeviceOption? SelectedOutputDevice { get; set; }

    /// <summary>Re-reads the device lists and selects the saved choices (kept, marked "not connected", if unplugged).</summary>
    private void FillAudioDevices(string? savedInput, string? savedOutput)
    {
        AudioDeviceCatalog catalog;
        try { catalog = AppServices.AudioDeviceLister?.Invoke() ?? new AudioDeviceCatalog([], []); }
        catch (Exception) { catalog = new AudioDeviceCatalog([], []); }

        SelectedInputDevice = Populate(InputDevices, catalog.Inputs, savedInput);
        SelectedOutputDevice = Populate(OutputDevices, catalog.Outputs, savedOutput);

        static AudioDeviceOption Populate(ObservableCollection<AudioDeviceOption> target,
            IReadOnlyList<AudioDeviceOption> found, string? saved)
        {
            target.Clear();
            target.Add(AudioDeviceOption.SystemDefault);
            foreach (var d in found) target.Add(d);
            if (string.IsNullOrEmpty(saved)) return AudioDeviceOption.SystemDefault;

            var match = target.FirstOrDefault(d => d.Id == saved);
            if (match != null) return match;

            var missing = new AudioDeviceOption(saved, saved + " (not connected)");
            target.Add(missing);
            return missing;
        }
    }

    // ----- station ID reminder (never transmits anything) -----

    [ObservableProperty]
    public partial bool IdReminderEnabled { get; set; }

    [ObservableProperty]
    public partial string IdReminderMinutesText { get; set; } = "10";

    // ----- APRS position beacon (§4.12) -----

    public bool AprsSupported => AppServices.LocationSource != null;

    [ObservableProperty]
    public partial bool AprsEnabled { get; set; }

    [ObservableProperty]
    public partial string AprsCallsign { get; set; } = "";

    [ObservableProperty]
    public partial string AprsPasscode { get; set; } = "";

    [ObservableProperty]
    public partial string AprsIntervalText { get; set; } = "10";

    [ObservableProperty]
    public partial int AprsSymbolIndex { get; set; }

    [ObservableProperty]
    public partial string AprsComment { get; set; } = "";

    [ObservableProperty]
    public partial bool AprsAddLinkedNode { get; set; }

    [ObservableProperty]
    public partial string AprsServer { get; set; } = NodeSettings.AprsDefaultServer;

    public string AprsStatusText => AppServices.AprsBeacon?.Status ?? "";

    // ----- troubleshooting -----

    [ObservableProperty]
    public partial bool DetailedLogging { get; set; }

    public bool LogSharingSupported => AppServices.LogSharer != null;

    /// <summary>Hands the log file to the platform (share sheet / file manager) and says what happened.</summary>
    [RelayCommand]
    private async Task SendLogsAsync()
    {
        ErrorText = "";
        StatusText = await AppServices.ShareLogsAsync();
    }

    // ----- run another node (desktop profiles, §4.11) -----

    /// <summary>Desktop only: NodeX can run again in another window as a different node.</summary>
    public bool ProfilesSupported => AppServices.ProfileOpener != null;

    /// <summary>Windows only: a desktop shortcut can be made for a new profile.</summary>
    public bool ProfileShortcutsSupported => AppServices.ProfileShortcutCreator != null;

    public string CurrentProfileText => $"This window is \"{AppProfiles.DisplayName(AppProfiles.Current)}\".";

    /// <summary>The other profiles on this PC (with "Main" when this window is not the main one).</summary>
    public ObservableCollection<ProfileEntry> OtherProfiles { get; } = [];

    public bool HasOtherProfiles => OtherProfiles.Count > 0;

    [ObservableProperty]
    public partial string NewProfileName { get; set; } = "";

    [ObservableProperty]
    public partial bool NewProfileShortcut { get; set; } = true;

    /// <summary>Re-reads the profile folders; called whenever Settings opens.</summary>
    public void RefreshProfiles()
    {
        OtherProfiles.Clear();
        if (!ProfilesSupported) return;
        if (AppProfiles.Current != null) OtherProfiles.Add(new ProfileEntry(null, OpenProfile));
        foreach (string p in AppProfiles.List())
        {
            // The window's own profile is never listed, so it cannot be removed from inside itself.
            if (!string.Equals(p, AppProfiles.Current, StringComparison.OrdinalIgnoreCase))
                OtherProfiles.Add(new ProfileEntry(p, OpenProfile, RemoveProfile));
        }
        if (string.IsNullOrWhiteSpace(NewProfileName)) NewProfileName = AppProfiles.SuggestName();
        OnPropertyChanged(nameof(HasOtherProfiles));
        OnPropertyChanged(nameof(CurrentProfileText));
    }

    private void OpenProfile(string? name)
    {
        string? error = AppServices.ProfileOpener?.Invoke(name);
        ErrorText = error ?? "";
        StatusText = error == null ? $"Opening \"{AppProfiles.DisplayName(name)}\" in its own window." : "";
    }

    /// <summary>
    /// Deletes an extra profile (after its row's Delete was pressed) and, on Windows, its desktop shortcut. Refused
    /// while that profile's window is open, since it is still using the folder.
    /// </summary>
    private void RemoveProfile(ProfileEntry entry)
    {
        StatusText = "";
        ErrorText = "";
        if (entry.Name is not { } name) return;
        if (AppServices.ProfileIsOpen?.Invoke(name) == true)
        {
            ErrorText = $"\"{name}\" is open in another window. Close that window, then press Remove again.";
            return;
        }
        try { AppProfiles.Delete(name); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException)
        {
            ErrorText = $"Could not remove \"{name}\": " + ex.Message;
            RefreshProfiles();
            return;
        }

        string? shortcutError = AppServices.ProfileShortcutRemover?.Invoke(name);
        RefreshProfiles();
        ErrorText = shortcutError ?? "";
        StatusText = $"Removed \"{name}\".";
    }

    /// <summary>
    /// Makes a new profile, opens it in its own window (which starts on its own Settings, ready for that node's
    /// number and password) and, on Windows, puts a shortcut to it on the desktop.
    /// </summary>
    [RelayCommand]
    private void AddProfile()
    {
        StatusText = "";
        if (AppServices.ProfileOpener is not { } opener) return;
        if (!AppProfiles.IsValidName(NewProfileName, out string? error))
        {
            ErrorText = error!;
            return;
        }
        if (AppProfiles.Exists(NewProfileName))
        {
            ErrorText = $"\"{AppProfiles.Normalize(NewProfileName)}\" already exists; use its Open button.";
            return;
        }
        if (AppProfiles.List().Count >= AppProfiles.MaxProfiles)
        {
            ErrorText = $"NodeX offers up to {AppProfiles.MaxProfiles} extra nodes.";
            return;
        }

        string name;
        try { name = AppProfiles.Create(NewProfileName); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            ErrorText = "Could not create it: " + ex.Message;
            return;
        }

        string? shortcutError = NewProfileShortcut ? AppServices.ProfileShortcutCreator?.Invoke(name) : null;
        string? openError = opener(name);
        NewProfileName = "";
        RefreshProfiles();

        ErrorText = openError ?? shortcutError ?? "";
        StatusText = openError != null
            ? ""
            : $"\"{name}\" is opening in its own window. Enter that node's number and password there."
              + (NewProfileShortcut && ProfileShortcutsSupported && shortcutError == null
                  ? $" Next time, use \"NodeX - {name}\" on your desktop."
                  : "");
    }

    // ----- appearance -----

    public bool PermissionsSupported => AppServices.PermissionsRequester != null;

    [RelayCommand]
    private void ReviewPermissions() => AppServices.PermissionsRequester?.Invoke();

    [ObservableProperty]
    public partial int ThemeIndex { get; set; }

    [ObservableProperty]
    public partial double TextScale { get; set; } = 1.0;

    // The user's own theme colours as edited here; saved with the rest of the form.
    private Dictionary<string, string> _themeColors = [];
    private List<ThemeColorRow>? _themeColorRows;

    /// <summary>The colours of the theme picked above (or the one "Follow system" is showing now).</summary>
    public IReadOnlyList<ThemeColorRow> ThemeColorRows
    {
        get
        {
            if (_themeColorRows == null)
            {
                _themeColorRows = ThemeColorSlots.All.Select(s => new ThemeColorRow(s.Slot, s.Label, SetThemeColor)).ToList();
                LoadThemeColorRows();
            }
            return _themeColorRows;
        }
    }

    private string EditedTheme => Appearance.ResolveEffectiveTheme(
        AppThemes.FromIndex(ThemeIndex), Avalonia.Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant);

    private void SetThemeColor(string slot, string? hex)
    {
        string key = ThemeColorSlots.Key(EditedTheme, slot);
        if (hex == null) _themeColors.Remove(key);
        else _themeColors[key] = hex;
    }

    private void LoadThemeColorRows()
    {
        if (_themeColorRows == null) return;
        string theme = EditedTheme;
        foreach (var row in _themeColorRows)
            row.Load(Appearance.ThemeColor(theme, row.Slot),
                _themeColors.TryGetValue(ThemeColorSlots.Key(theme, row.Slot), out var hex) ? hex : null);
    }

    partial void OnThemeIndexChanged(int value) => LoadThemeColorRows();

    [RelayCommand]
    private void ResetThemeColors()
    {
        foreach (var (slot, _) in ThemeColorSlots.All) SetThemeColor(slot, null);
        LoadThemeColorRows();
    }

    [ObservableProperty]
    public partial int FavoriteColorIndex { get; set; }

    [ObservableProperty]
    public partial int FavoriteActiveColorIndex { get; set; }

    // ----- advanced -----

    [ObservableProperty]
    public partial string RegistrationUrl { get; set; } = AslRegistrationService.DefaultRegistrationUrl;

    [ObservableProperty]
    public partial string IaxPortText { get; set; } = Iax2Protocol.DefaultPort.ToString(CultureInfo.InvariantCulture);

    // ----- feedback -----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string StatusText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsBusy { get; set; }

    public bool HasError => !string.IsNullOrEmpty(ErrorText);
    public bool HasStatus => !string.IsNullOrEmpty(StatusText);
    public bool IsIdle => !IsBusy;

    /// <summary>Raised after settings were validated and saved.</summary>
    public event Action? Saved;

    /// <summary>Raised when the user dismisses the screen without saving.</summary>
    public event Action? Cancelled;

    /// <summary>Raised when the user taps "Manage private nodes…" inside Settings.</summary>
    public event Action? ManagePrivateNodesRequested;

    private Dictionary<string, string> _favoriteLabels = [];
    private List<PrivateNodeEntry> _privateNodes = [];
    private Dictionary<string, string> _loadedAutoConnectByNode = new(StringComparer.Ordinal);

    // The settings the form was filled from. Saving starts from these, so a setting the form does not show (such as
    // IaxRegistration) keeps its value instead of silently reverting to its default (2026-11-21 review).
    private NodeSettings _loadedSettings = new();

    public string PrivateNodesSummaryText => _privateNodes.Count switch
    {
        0 => "No private nodes saved yet.",
        1 => "1 private node saved (included in settings export; no secrets).",
        _ => $"{_privateNodes.Count} private nodes saved (included in settings export; no secrets)."
    };

    [RelayCommand]
    private void ManagePrivateNodes() => ManagePrivateNodesRequested?.Invoke();

    /// <summary>Fills the form from the saved configuration.</summary>
    public async Task LoadAsync()
    {
        var cfg = await _config.LoadAsync();
        AprsPasscode = await _config.GetAprsPasscodeAsync() ?? "";
        OnPropertyChanged(nameof(AprsSupported));
        OnPropertyChanged(nameof(AprsStatusText));
        FillForm(cfg.Settings, cfg.Password ?? "");

        // Platform capabilities are plain properties read at bind time; re-announce them each time Settings opens.
        OnPropertyChanged(nameof(AudioRouteSupported));
        OnPropertyChanged(nameof(HardwareKeysSupported));
        OnPropertyChanged(nameof(DesktopKeyPttSupported));
        OnPropertyChanged(nameof(CarTalkSupported));
        OnPropertyChanged(nameof(ProfilesSupported));
        OnPropertyChanged(nameof(ProfileShortcutsSupported));
        RefreshProfiles();
        OnPropertyChanged(nameof(LogSharingSupported));
        OnPropertyChanged(nameof(PermissionsSupported));
        OnPropertyChanged(nameof(AudioHistoryUsageText));

        ShowPassword = false;
        TransferPassphrase = "";
        ErrorText = "";
        StatusText = "";
    }

    private void FillForm(NodeSettings s, string password)
    {
        _loadedSettings = s;
        ThemeIndex = AppThemes.IndexOf(s.Theme);
        TextScale = s.TextScale;
        _themeColors = ThemeColorSlots.Clean(s.ThemeColors);
        LoadThemeColorRows();
        FavoriteColorIndex = FavoriteColors.IndexOf(s.FavoriteColor);
        FavoriteActiveColorIndex = FavoriteColors.ActiveIndexOf(s.FavoriteActiveColor);
        NodeNumber = s.NodeNumber;
        Password = password;
        _loadedAutoConnectByNode.Clear();
        var autoDisplay = new List<string>();
        foreach (string raw in s.GetEffectiveAutoConnectNodes())
        {
            if (ManualNodeAddress.TryParse(raw, out var parsed, out _) && parsed != null)
            {
                if (parsed.IsPrivate)
                    _loadedAutoConnectByNode[parsed.Node] = parsed.CanonicalInput;
                autoDisplay.Add(parsed.Node);
            }
            else
            {
                autoDisplay.Add(raw);
            }
        }
        AutoConnectText = string.Join(", ", autoDisplay);
        FavoritesText = string.Join(", ", s.FavoriteNodes);
        SaveAudioHistory = s.SaveAudioHistory;
        AudioHistoryLimitIndex = LimitIndexFor(s.AudioHistoryMaxClips);
        OnPropertyChanged(nameof(AudioHistoryUsageText));
        _favoriteLabels = new Dictionary<string, string>(s.FavoriteLabels);
        _privateNodes = (s.PrivateNodes ?? []).ToList();
        OnPropertyChanged(nameof(PrivateNodesSummaryText));
        RegisterOnStartup = s.RegisterOnStartup;
        AutoReconnect = s.AutoReconnect;
        TogglePtt = s.TogglePtt;
        DefaultToSpeaker = s.DefaultToSpeaker;
        CarPtt = s.CarPtt;
        MediaKeyPtt = s.MediaKeyPtt;
        CarRadioMix = s.CarRadioMix;
        CarWheelIndex = (int)s.CarPttWheel;
        HardwarePttKey = s.HardwarePttKey;
        _blePttProfile = s.GetBlePttProfile();
        BleButtonName = _blePttProfile?.DeviceName ?? "";
        OnPropertyChanged(nameof(HasBleButton));
        OnPropertyChanged(nameof(BleSummaryText));
        TimeOutSecondsText = s.TimeOutTimerSeconds.ToString(CultureInfo.InvariantCulture);
        MicGain = s.MicGain;
        MicProcessing = s.MicProcessing;
        TxAutoLevel = s.TxAutoLevel;
        MicNoiseReductionIndex = (int)NodeX.Core.Audio.MicNoiseReductionPolicy.Sanitize(s.MicNoiseReduction);
        StrongNoiseReductionInCar = s.StrongNoiseReductionInCar;
        RxGain = s.RxGain;
        RxAutoLevel = s.RxAutoLevel;
        RxLoudnessBoost = s.RxLoudnessBoost;
        FillAudioDevices(s.InputDeviceId, s.OutputDeviceId);
        IdReminderEnabled = s.IdReminderEnabled;
        IdReminderMinutesText = s.IdReminderMinutes.ToString(CultureInfo.InvariantCulture);
        DetailedLogging = s.DetailedLogging;
        AprsEnabled = s.AprsEnabled;
        AprsCallsign = s.AprsCallsign;
        AprsIntervalText = s.AprsIntervalMinutes.ToString(CultureInfo.InvariantCulture);
        AprsSymbolIndex = (int)s.AprsSymbol;
        AprsComment = s.AprsComment;
        AprsAddLinkedNode = s.AprsAddLinkedNode;
        AprsServer = s.AprsServer;
        CastAppId = s.CastAppId;
        CastMuteLocalSpeaker = s.CastMuteLocalSpeaker;
        RegistrationUrl = s.RegistrationUrl;
        IaxPortText = s.IaxPort.ToString(CultureInfo.InvariantCulture);
    }

    // ----- move settings to another device -----

    /// <summary>Optional passphrase: with it, the node password travels in the export (encrypted).</summary>
    [ObservableProperty]
    public partial string TransferPassphrase { get; set; } = "";

    /// <summary>
    /// The settings as currently shown on screen, as an export document; null (with <see cref="ErrorText"/> set)
    /// when the form has problems. Includes the node password only if a passphrase is entered.
    /// </summary>
    public string? BuildExport()
    {
        StatusText = "";
        if (!TryBuild(out var settings, out var issues))
        {
            ErrorText = "Fix these before exporting:" + Environment.NewLine + Format(issues);
            return null;
        }

        ErrorText = "";
        return SettingsTransfer.Export(settings, Password, TransferPassphrase);
    }

    /// <summary>Tells the user what an export contained, once it has been written or copied.</summary>
    public void NoteExported(string where)
    {
        ErrorText = "";
        StatusText = string.IsNullOrEmpty(TransferPassphrase)
            ? $"Settings {where}. The node password was not included; enter it on the other device."
            : $"Settings {where}, with the node password encrypted by your passphrase.";
    }

    public void NoteTransferError(string message)
    {
        StatusText = "";
        ErrorText = message;
    }

    /// <summary>
    /// Loads an export into the form. Nothing is saved until the user presses Save, so the usual checks apply
    /// and they can review the values first. A password in the file replaces the one on screen; a file without
    /// one leaves the current password alone.
    /// </summary>
    public bool ApplyImport(string? text)
    {
        var result = SettingsTransfer.TryImport(text, TransferPassphrase);
        if (!result.Success)
        {
            NoteTransferError(result.Error ?? "Could not import settings.");
            return false;
        }

        FillForm(result.Settings!, result.Password ?? Password);
        ErrorText = "";
        StatusText = result.Password != null
            ? "Imported, including the node password. Review, then press Save."
            : "Imported. Enter the node password if this device doesn't have it yet, then press Save.";
        return true;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (AppServices.BlePtt.IsLearning) AppServices.BlePtt.CancelLearn();   // a half-finished setup is discarded
        StopEchoTest();
        StatusText = "";
        if (!TryBuild(out var settings, out var issues))
        {
            ErrorText = Format(issues);
            return;
        }

        IsBusy = true;
        try
        {
            // Before the settings, so the beacon never sees "enabled" without its passcode.
            if (AprsSupported) await _config.SetAprsPasscodeAsync(AprsPasscode.Trim());
            var result = await _config.SaveAsync(settings, Password);
            if (!result.Success)
            {
                ErrorText = Format(result.Issues);
                return;
            }

            ErrorText = "";
            StatusText = "Saved.";
            if (settings.AprsEnabled) AppServices.LocationPermissionRequester?.Invoke();
            Saved?.Invoke();
        }
        catch (Exception ex)
        {
            ErrorText = $"Could not save settings: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        AppServices.HardwarePtt.CancelLearn();
        AppServices.BlePtt.CancelLearn();
        StopEchoTest();
        ErrorText = "";
        StatusText = "";
        Cancelled?.Invoke();
    }

    /// <summary>Registers the node right now with the values on screen (nothing is saved).</summary>
    [RelayCommand]
    private async Task TestRegistrationAsync()
    {
        StatusText = "";
        if (!TryBuild(out var settings, out var issues))
        {
            ErrorText = Format(issues);
            return;
        }

        ErrorText = "";
        IsBusy = true;
        StatusText = "Contacting AllStarLink…";
        try
        {
            await using var service = _registrationFactory(
                new AslRegistrationConfig(settings.NodeNumber, Password, settings.IaxPort, settings.RegistrationUrl));
            bool ok = await service.SendHeartbeatAsync();
            if (ok) StatusText = $"Success: {service.LastStatusMessage}";
            else
            {
                StatusText = "";
                ErrorText = service.LastStatusMessage;
            }
        }
        catch (Exception ex)
        {
            StatusText = "";
            ErrorText = $"Registration test failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Builds <see cref="NodeSettings"/> from the form, collecting every problem found.</summary>
    private bool TryBuild(out NodeSettings settings, out List<SettingsIssue> issues)
    {
        issues = [];

        int timeout = 180;
        if (!int.TryParse(TimeOutSecondsText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out timeout))
            issues.Add(new(NodeSettingsValidator.Fields.TimeOutTimerSeconds, "Time-out timer must be a whole number of seconds."));

        int idMinutes = 10;
        if (!int.TryParse(IdReminderMinutesText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out idMinutes))
            issues.Add(new(NodeSettingsValidator.Fields.IdReminderMinutes, "ID reminder interval must be a whole number of minutes."));

        int port = Iax2Protocol.DefaultPort;
        if (!int.TryParse(IaxPortText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out port))
            issues.Add(new(NodeSettingsValidator.Fields.IaxPort, "IAX port must be a whole number."));

        if (!int.TryParse(AprsIntervalText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int aprsMinutes))
            issues.Add(new(NodeSettingsValidator.Fields.AprsInterval, "APRS interval must be a whole number of minutes."));
        if (AprsEnabled && !NodeX.Core.Aprs.AprsPacket.IsValidPasscode(AprsPasscode.Trim()))
            issues.Add(new(NodeSettingsValidator.Fields.AprsPasscode, "Enter your APRS-IS passcode (a number up to 32767)."));

        var favoriteNodes = FavoritesText
            .Split([',', ' ', ';', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        var favoriteSet = favoriteNodes.ToHashSet(StringComparer.Ordinal);

        var autoConnect = AutoConnectText
            .Split([',', ' ', ';', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(token =>
            {
                if (NodeSettingsValidator.IsValidNodeNumber(token))
                {
                    if (_loadedAutoConnectByNode.TryGetValue(token, out string? existingPrivate))
                        return existingPrivate;
                    if (!favoriteSet.Contains(token)
                        && _privateNodes.FirstOrDefault(p => p.Node == token) is { } savedPrivate)
                        return savedPrivate.CanonicalInput;
                }
                return token;
            })
            .ToList();

        settings = _loadedSettings with
        {
            Theme = AppThemes.FromIndex(ThemeIndex),
            TextScale = TextScale,
            ThemeColors = new Dictionary<string, string>(_themeColors),
            FavoriteColor = FavoriteColors.FromIndex(FavoriteColorIndex),
            FavoriteActiveColor = FavoriteColors.ActiveFromIndex(FavoriteActiveColorIndex),
            NodeNumber = NodeNumber,
            DefaultTargetNode = "",
            AutoConnectNodes = autoConnect,
            FavoriteNodes = favoriteNodes,
            SaveAudioHistory = SaveAudioHistory,
            AudioHistoryMaxClips = AudioHistoryLimits[Math.Clamp(AudioHistoryLimitIndex, 0, AudioHistoryLimits.Length - 1)],
            FavoriteLabels = _favoriteLabels,   // names are edited on the main screen; Normalize drops any for removed favourites
            PrivateNodes = _privateNodes.ToList(),
            RegistrationUrl = RegistrationUrl,
            IaxPort = port,
            RegisterOnStartup = RegisterOnStartup,
            AutoReconnect = AutoReconnect,
            MicGain = (float)MicGain,
            MicProcessing = MicProcessing,
            TxAutoLevel = TxAutoLevel,
            MicNoiseReduction = NodeX.Core.Audio.MicNoiseReductionPolicy.Sanitize((NodeX.Core.Audio.MicNoiseReductionMode)MicNoiseReductionIndex),
            StrongNoiseReductionInCar = StrongNoiseReductionInCar,
            RxGain = (float)RxGain,
            RxAutoLevel = RxAutoLevel,
            RxLoudnessBoost = RxLoudnessBoost,
            InputDeviceId = SelectedInputDevice?.Id,
            OutputDeviceId = SelectedOutputDevice?.Id,
            TimeOutTimerSeconds = timeout,
            TogglePtt = TogglePtt,
            DefaultToSpeaker = DefaultToSpeaker,
            CarPtt = CarPtt,
            MediaKeyPtt = MediaKeyPtt,
            CarRadioMix = CarRadioMix,
            CarPttWheel = CarPtt && CarWheelIndex is >= 1 and <= 2 ? (CarWheelTalk)CarWheelIndex : CarWheelTalk.Off,
            HardwarePttKey = HardwarePttKey,
            BlePttAddress = _blePttProfile?.DeviceAddress ?? "",
            BlePttName = _blePttProfile?.DeviceName ?? "",
            BlePttCharacteristic = _blePttProfile?.CharacteristicUuid ?? "",
            BlePttPress = _blePttProfile?.PressHex ?? "",
            BlePttRelease = _blePttProfile?.ReleaseHex ?? "",
            IdReminderEnabled = IdReminderEnabled,
            IdReminderMinutes = idMinutes,
            CastAppId = CastAppId,
            CastMuteLocalSpeaker = CastMuteLocalSpeaker,
            DetailedLogging = DetailedLogging,
            AprsEnabled = AprsEnabled,
            AprsCallsign = AprsCallsign,
            AprsIntervalMinutes = aprsMinutes,
            AprsSymbol = (NodeX.Core.Aprs.AprsSymbol)Math.Max(0, AprsSymbolIndex),
            AprsComment = AprsComment,
            AprsAddLinkedNode = AprsAddLinkedNode,
            AprsServer = AprsServer
        };

        // Skip range checks for values that failed to parse; they already have a clearer message.
        var unparsed = issues.Select(p => p.Field).ToHashSet();
        var rules = NodeSettingsValidator.Validate(settings, Password)
            .Where(i => !unparsed.Contains(i.Field))
            .ToList();
        issues.AddRange(rules);
        if (Appearance.ReadabilityProblem(settings) is { } unreadable)
            issues.Add(new(nameof(NodeSettings.ThemeColors), unreadable));

        return issues.Count == 0;
    }

    private static int LimitIndexFor(int maxClips)
    {
        for (int i = 0; i < AudioHistoryLimits.Length; i++)
            if (maxClips <= AudioHistoryLimits[i]) return i;
        return AudioHistoryLimits.Length - 1;
    }

    private static string Format(IEnumerable<SettingsIssue> issues) =>
        string.Join(Environment.NewLine, issues.Select(i => "• " + i.Message));
}
