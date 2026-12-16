using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NodeX.Core;
using NodeX.Core.Audio;
using NodeX.Core.Settings;

namespace NodeX.UI.ViewModels;

/// <summary>A saved favourite: the node number and its friendly name (empty when none was given).</summary>
public sealed record FavoriteItem(string Node, string Label, bool IsAutoConnect = false) : System.ComponentModel.INotifyPropertyChanged
{
    private bool _isActive;

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The node is in use on the network (see <see cref="NodeX.Core.KeyedNodes"/>). Changed in place so an
    /// open menu or a drag is not disturbed.</summary>
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value) return;
            _isActive = value;
            PropertyChanged?.Invoke(this, new(nameof(IsActive)));
            PropertyChanged?.Invoke(this, new(nameof(AutomationName)));
        }
    }

    // Activity and listeners are not part of which favourite this is.
    public bool Equals(FavoriteItem? other) =>
        other != null && Node == other.Node && Label == other.Label && IsAutoConnect == other.IsAutoConnect;
    public override int GetHashCode() => HashCode.Combine(Node, Label, IsAutoConnect);

    public bool HasLabel => Label.Length > 0;

    /// <summary>Main line of the quick-recall button: the name, or the number when there is no name.</summary>
    public string Title => HasLabel ? Label : Node;

    public string AutomationName =>
        (HasLabel ? $"Connect to {Label}, node {Node}" : $"Connect to node {Node}") + (IsActive ? ", active now" : "");

    public string AutoConnectMenuHeader => IsAutoConnect
        ? "Remove auto-connect on startup"
        : "Auto-connect on startup";

    /// <summary>stats.allstarlink.org bubble chart (network map) for this node.</summary>
    public Uri? BubbleChartUri => NodeX.Core.AllStarStatsLinks.BubbleChart(Node);
    public bool HasBubbleChart => BubbleChartUri != null;
}

/// <summary>A saved private node chip shown alongside favourites, clearly marked as private (§4.9).</summary>
public sealed record PrivateFavoriteItem(PrivateNodeEntry Entry, bool IsAutoConnect = false)
{
    public string Title => !string.IsNullOrWhiteSpace(Entry.Name) ? Entry.Name!.Trim() : $"Node {Entry.Node}";
    public string Subtitle => !string.IsNullOrWhiteSpace(Entry.Name) ? $"Node {Entry.Node}" : "";
    public bool HasSubtitle => Subtitle.Length > 0;
    public string CanonicalTarget => Entry.CanonicalInput;
    public string AutomationName => $"Connect to private node {Title}, node {Entry.Node}";
    public string AutoConnectMenuHeader => IsAutoConnect
        ? "Remove auto-connect on startup"
        : "Auto-connect on startup";
}

/// <summary>
/// Main console. All real work is delegated to <see cref="NodeRuntime"/> (registration, the active
/// <see cref="NodeLink"/>); this class only translates runtime events into bindable state on the UI thread.
/// </summary>
public partial class MainViewModel : ViewModelBase, IDisposable
{
    private const string NotSet = "not set";

    private readonly NodeRuntime _runtime;
    private DispatcherTimer? _timer;
    private DispatcherTimer? _activityTimer;
    private readonly KeyedNodes? _keyedNodes;
    private bool _wasLinkActive;

    /// <summary>
    /// Keeps the "Last heard 3:03 PM (4 min ago)" age text current. It is separate from the 100 ms meter timer
    /// (which is stopped in the background and runs at Background priority) so a row can never stay stuck on
    /// "just now" after the screen comes back.
    /// </summary>
    private DispatcherTimer? _ageTimer;

    internal bool MeterTimerRunning => _timer?.IsEnabled == true;
    internal bool AgeTimerRunning => _ageTimer?.IsEnabled == true;
    private Action? _unhookBle;
    private readonly Action _acknowledgeId;
    private bool _disposed;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer?.Stop();
        _ageTimer?.Stop();
        _gainSaveCts?.Cancel();
        _gainSaveCts?.Dispose();
        _gainSaveCts = null;
        _sortSaveCts?.Cancel();
        _sortSaveCts?.Dispose();
        _sortSaveCts = null;
        _idReminder.Dispose();
        History.Dispose();
        Cast.StateChanged -= OnCastStateChanged;
        _castManager.Notice -= OnCastNotice;
        Cast.Dispose();
        _runtime.RegistrationChanged -= OnRegistrationChanged;
        _runtime.LocalStationChanged -= OnLocalStationChanged;
        _runtime.LinkAdded -= OnRuntimeLinkAdded;
        _runtime.LinkRemoved -= OnRuntimeLinkRemoved;
        _runtime.ConnectionsChanged -= OnConnectionsChanged;
        _runtime.LinkActivityChanged -= OnRuntimeLinkActivityChanged;
        _runtime.ErrorOccurred -= OnRuntimeError;
        _runtime.Notice -= LogActivity;
        _runtime.ReconnectChanged -= OnRuntimeReconnect;
        _runtime.ConfigService.Changed -= OnRuntimeConfigChanged;
        _runtime.Transmit.Changed -= OnTransmitChanged;
        _runtime.LinkActiveChanged -= OnLinkActiveChanged;
        AppServices.HardwarePtt.Pressed -= OnHardwarePtt;
        AppServices.DeepLinkReceived -= OnDeepLinkReceived;
        AppServices.ScreenResumed -= OnScreenResumed;
        lock (BleHookGate)
        {
            _unhookBle?.Invoke();
            if (ReferenceEquals(s_unhookBle, _unhookBle)) s_unhookBle = null;
            _unhookBle = null;
        }
        if (ReferenceEquals(AppServices.AcknowledgeIdHandler, _acknowledgeId)) AppServices.AcknowledgeIdHandler = null;
        foreach (var watch in _watches.Values) watch.Detach();
        _watches.Clear();
    }

    private void RefreshLastHeardAges()
    {
        foreach (var item in LinkItems) item.UpdateLastHeardText();
    }
    private volatile float _micMeter;   // written on audio threads, applied by the UI timer
    private DateTime? _backgroundedAt;
    private bool _isForeground = true;
    private bool _needsLinkReorder;

    /// <summary>Per-link event hookups and receive meter; touched on the UI thread only.</summary>
    private readonly Dictionary<NodeLink, LinkWatch> _watches = [];

    /// <summary>Nodes seen sending KEY, kept across reconnects (a fresh call has not seen its first KEY yet).</summary>
    private readonly HashSet<string> _keySenders = [];

    private sealed class LinkWatch
    {
        public volatile float RxLevel;   // written on that link's playout thread
        public bool Keyed;               // from KEY/UNKEY control frames (UI thread)
        public long LastVoiceTicks;      // Environment.TickCount64 of the last voice frame (network thread)
        public long LastSoundTicks;      // ...of the last voice frame with sound in it (RxActivity.HasSound)
        public long KeyedAtTicks;        // when the last KEY arrived (RxActivity.KnownKeySender after a reconnect)
        public bool LoggedVoiceOnly;     // diagnostic: "lit by voice without KEY" logged for this transmission
        public double LastSoundDbfs;     // RMS level of the last frame with sound (diagnostic only)
        public string Node = "";
        public string? LastLinkSummary;  // deduplicates periodic app_rpt "L " link-list frames
        public Action Detach = static () => { };
    }

    /// <summary>The link that transmits (the runtime's transmit link), or null.</summary>
    private NodeLink? TxLink => _runtime.Link;

    // --- Station & Header Properties ---
    [ObservableProperty]
    public partial string LocalNodeNumber { get; set; } = NotSet;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StationAutomationName), nameof(WindowTitle))]
    public partial string StationDisplayText { get; set; } = "Node not set";

    public string StationAutomationName => $"Station: {StationDisplayText}";

    /// <summary>"NodeX", or "NodeX (Node 2)" in another profile's window, so two windows are easy to tell apart (§4.11).</summary>
    private static string AppTitle =>
        NodeX.Core.Settings.AppProfiles.Current is { } profile ? $"NodeX ({profile})" : "NodeX";

    public string WindowTitle =>
        string.Equals(StationDisplayText, "Node not set", StringComparison.OrdinalIgnoreCase)
            ? $"{AppTitle} — AllStarLink Radioless Node"
            : $"{AppTitle} — Station: {StationDisplayText}";

    public string IdReminderText =>
        !string.IsNullOrWhiteSpace(_runtime.LocalStation?.Callsign)
            ? $"Time to identify (say {_runtime.LocalStation!.Callsign.Trim()})."
            : "Time to identify (say your callsign).";

    [ObservableProperty]
    public partial bool IsAslRegistered { get; set; }

    [ObservableProperty]
    public partial string AslStatusText { get; set; } = "Not registered";

    [ObservableProperty]
    public partial string BleStatusText { get; set; } = "BT PTT: not set up";

    [ObservableProperty]
    public partial bool IsBleConnected { get; set; }

    // --- Exit and Back ---
    public bool CanExit => AppServices.CanExit;

    /// <summary>Raised on the UI thread after everything has been stopped; the app shell ends the process.</summary>
    public event Action? ExitRequested;

    /// <summary>"Exit NodeX": hang up, stop registering, stop all background work, then close the app.</summary>
    [RelayCommand]
    public async Task ExitAsync()
    {
        LogActivity("Exiting NodeX…");
        try
        {
            await _runtime.ExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex)
        {
            LogActivity($"[ERROR] Exit: {ex.Message}");
        }
        OnUi(() => ExitRequested?.Invoke());
    }

    /// <summary>
    /// Back button: closes the top full-screen panel if one is open and returns true; otherwise returns false so
    /// the head can leave the app running in the background (Back is not Exit).
    /// </summary>
    public bool CloseTopOverlay()
    {
        if (IsCastOpen) { IsCastOpen = false; return true; }
        if (IsHistoryOpen) { IsHistoryOpen = false; _ = History.StopPlaybackAsync(); return true; }
        if (IsPrivateNodesOpen) { IsPrivateNodesOpen = false; return true; }
        if (IsSearchOpen) { IsSearchOpen = false; return true; }
        if (IsSettingsOpen) { IsSettingsOpen = false; return true; }
        return false;
    }

    // --- Chromecast overlay ---
    private readonly NodeX.Core.Cast.CastSessionManager _castManager;
    public CastViewModel Cast { get; }

    [ObservableProperty]
    public partial bool IsCastOpen { get; set; }

    public bool IsCasting => Cast.IsCasting;
    public string CastAutomationName => IsCasting
        ? $"Casting to {Cast.ActiveDeviceName}"
        : "Cast screen and sound to Chromecast";
    public string CastToolTip => IsCasting
        ? Cast.StatusText
        : "Cast screen & sound to Chromecast";

    [RelayCommand]
    public void OpenCast()
    {
        Cast.OnOpened();
        IsCastOpen = true;
    }

    // --- Zello-style Audio Replay / History overlay ---
    public AudioHistoryViewModel History { get; }

    [ObservableProperty]
    public partial bool IsHistoryOpen { get; set; }

    [RelayCommand]
    public void OpenHistory()
    {
        History.OnOpened();
        IsHistoryOpen = true;
    }

    // --- Private / manually addressed nodes overlay (§4.9) ---
    public PrivateNodesViewModel PrivateNodes { get; }

    [ObservableProperty]
    public partial bool IsPrivateNodesOpen { get; set; }

    [RelayCommand]
    public void OpenPrivateNodes()
    {
        PrivateNodes.OpenList();
        IsPrivateNodesOpen = true;
    }

    [RelayCommand]
    public void OpenAddPrivateNode()
    {
        PrivateNodes.OpenAdd();
        IsPrivateNodesOpen = true;
    }

    [RelayCommand]
    public void QuickSavePrivateTarget()
    {
        if (ManualNodeAddress.TryParse(TargetNodeInput, out var addr, out _) && addr is { IsPrivate: true })
        {
            PrivateNodes.OpenAdd(addr);
            IsPrivateNodesOpen = true;
        }
        else
        {
            OpenAddPrivateNode();
        }
    }

    /// <summary>
    /// Opens the pre-filled confirmation screen for a <c>nodex://add?...</c> link (§4.9).
    /// Never connects and never saves automatically.
    /// </summary>
    public bool OpenDeepLink(string uri)
    {
        if (!ManualNodeAddress.TryParseShareUri(uri, out var entry, out string? error) || entry == null)
        {
            LogActivity($"[ERROR] Invalid shared link: {error}");
            return false;
        }
        PrivateNodes.OpenAdd(entry.ToManualAddress(), entry.Name, fromDeepLink: true);
        IsPrivateNodesOpen = true;
        LogActivity($"Opened shared private node link for {entry.DisplayAddress} (review and save to keep).");
        return true;
    }

    private void OnDeepLinkReceived(string uri) => OnUi(() => OpenDeepLink(uri));

    private async Task<(bool Success, string? Error)> SavePrivateNodeEntryAsync(PrivateNodeEntry entry, PrivateNodeEntry? replacing)
    {
        var cfg = _runtime.Config;
        if (!cfg.IsComplete || cfg.Password == null)
            return (false, "Finish your Settings (node number and password) before saving private nodes.");

        var list = (cfg.Settings.PrivateNodes ?? []).ToList();
        int replaceIndex = replacing != null ? list.FindIndex(p => p.Key == replacing.Key) : -1;

        bool duplicate = list.Where((_, idx) => idx != replaceIndex).Any(p => p.Key == entry.Key);
        if (duplicate)
            return (false, $"Private node {entry.DisplayAddress} is already saved.");

        if (replaceIndex >= 0) list[replaceIndex] = entry;
        else list.Add(entry);

        try
        {
            var result = await _runtime.ConfigService.SaveAsync(cfg.Settings with { PrivateNodes = list }, cfg.Password);
            if (!result.Success)
                return (false, string.Join(" ", result.Issues.Select(i => i.Message)));
            LogActivity($"Saved private node {entry.DisplayAddress}{(string.IsNullOrWhiteSpace(entry.Name) ? "" : $" ({entry.Name})")}.");
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, $"Could not save private node: {ex.Message}");
        }
    }

    private async Task<bool> RemovePrivateNodeEntryAsync(PrivateNodeEntry entry)
    {
        var cfg = _runtime.Config;
        if (!cfg.IsComplete || cfg.Password == null) return false;

        var list = (cfg.Settings.PrivateNodes ?? []).Where(p => p.Key != entry.Key).ToList();
        try
        {
            var result = await _runtime.ConfigService.SaveAsync(cfg.Settings with { PrivateNodes = list }, cfg.Password);
            if (result.Success) LogActivity($"Removed private node {entry.DisplayAddress}.");
            return result.Success;
        }
        catch (Exception ex)
        {
            LogActivity($"[ERROR] Could not remove private node: {ex.Message}");
            return false;
        }
    }

    // --- Find-a-node overlay ---
    public NodeSearchViewModel Search { get; }

    [ObservableProperty]
    public partial bool IsSearchOpen { get; set; }

    [RelayCommand]
    public void OpenSearch()
    {
        IsSearchOpen = true;
        Search.Opened();
    }

    /// <summary>Adds or removes a favourite and saves it; false when it could not be saved.</summary>
    private Task<bool> SetFavoriteAsync(string node, bool favorite) =>
        UpdateFavoriteAsync(node, favorite, favorite ? SuggestLabel(node) : null);

    /// <summary>A starting name for a node chosen from "Find a node": its frequency/name, else its callsign.</summary>
    private string? SuggestLabel(string node)
    {
        var hit = Search.Results.FirstOrDefault(r => r.NodeNumber == node)?.Node;
        if (hit == null) return null;
        string text = hit.Description.Trim();
        if (text.Length == 0) text = hit.Callsign.Trim();
        return text.Length == 0 ? null : text;
    }

    /// <summary>
    /// Adds, removes or renames a favourite. <paramref name="label"/> replaces the stored name when non-empty; an
    /// empty or null label keeps the name already saved.
    /// </summary>
    private async Task<bool> UpdateFavoriteAsync(string node, bool favorite, string? label)
    {
        var cfg = _runtime.Config;
        if (!cfg.IsComplete || cfg.Password == null)
        {
            LogActivity("[ERROR] Finish your Settings before saving favorites.");
            return false;
        }

        var list = cfg.Settings.FavoriteNodes.ToList();
        var labels = new Dictionary<string, string>(cfg.Settings.FavoriteLabels);
        if (favorite)
        {
            if (!list.Contains(node)) list.Add(node);
            if (!string.IsNullOrWhiteSpace(label)) labels[node] = label.Trim();
        }
        else
        {
            list.Remove(node);
            labels.Remove(node);
        }

        try
        {
            var result = await _runtime.ConfigService.SaveAsync(
                cfg.Settings with { FavoriteNodes = list, FavoriteLabels = labels }, cfg.Password);
            return result.Success;
        }
        catch (Exception ex)
        {
            LogActivity($"[ERROR] Could not save favorites: {ex.Message}");
            return false;
        }
    }

    // --- Settings overlay ---
    public SettingsViewModel Settings { get; }

    [ObservableProperty]
    public partial bool IsSettingsOpen { get; set; }

    // --- Connection & Target Node Properties ---
    [ObservableProperty]
    public partial string TargetNodeInput { get; set; } = "";

    [ObservableProperty]
    public partial string ConnectedNodeDisplay { get; set; } = "Not Connected";

    [ObservableProperty]
    public partial string ConnectedNodeDetails { get; set; } = "Enter a node number to connect";

    [ObservableProperty]
    public partial string ConnectionStateBadgeText { get; set; } = "DISCONNECTED";

    [ObservableProperty]
    public partial string LatencyText { get; set; } = "-- ms";

    // --- Linked nodes: up to NodeRuntime.MaxLinks at once, one of them the transmit node ---

    /// <summary>One row per linked node, ordered by recent activity or connect order.</summary>
    public ObservableCollection<LinkItemViewModel> LinkItems { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LinkSortButtonText), nameof(LinkSortAutomationName), nameof(LinkSortToolTip))]
    public partial bool SortLinksByActivity { get; set; } = true;

    public string LinkSortButtonText => SortLinksByActivity ? "Sort: Recent" : "Sort: Fixed";

    public string LinkSortAutomationName => SortLinksByActivity
        ? "Link sort order: most recent activity first. Activate to switch to fixed connect order."
        : "Link sort order: fixed connect order. Activate to switch to most recent activity first.";

    public string LinkSortToolTip => SortLinksByActivity
        ? "Most recently active node moves to the top (muted nodes stay put). Click to freeze in connect order."
        : "Links stay in connect order. Click to move the most recently active node to the top.";

    [RelayCommand]
    public void ToggleSortLinksByActivity()
    {
        SortLinksByActivity = !SortLinksByActivity;
        ReorderLinkItems(_runtime.Connections);
        ScheduleSaveLinkSort();
    }

    public bool HasLinks => LinkItems.Count > 0;
    public bool HasMultipleLinks => LinkItems.Count > 1;

    /// <summary>Footnote under the linked nodes; follows <see cref="NodeRuntime.MaxLinks"/>.</summary>
    public string LinkHintText =>
        $"Up to {NodeRuntime.MaxLinks} nodes at once. Received audio from every node is mixed; your voice goes only to the transmit node.";

    /// <summary>"2 / 8 linked".</summary>
    public string LinkCountText => $"{LinkItems.Count} / {NodeRuntime.MaxLinks} linked";

    /// <summary>"Disconnect" for one link, "Disconnect all" for several.</summary>
    public string DisconnectAllText => HasMultipleLinks ? "Disconnect all" : "Disconnect";

    /// <summary>True when the user clicked "Disconnect all" with multiple links up and is asked to confirm.</summary>
    [ObservableProperty]
    public partial bool IsConfirmingDisconnectAll { get; set; }

    /// <summary>The transmit node's link is up.</summary>
    public bool IsConnected => TxLink?.Session.State == Iax2SessionState.Connected;

    /// <summary>True while the runtime is automatically re-dialling a lost link.</summary>
    [ObservableProperty]
    public partial bool IsReconnecting { get; set; }

    partial void OnIsReconnectingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanConnect));
        OnPropertyChanged(nameof(CanDisconnect));
    }

    /// <summary>Connect adds a link, so it stays available until <see cref="NodeRuntime.MaxLinks"/> are linked.</summary>
    public bool CanConnect => LinkItems.Count < NodeRuntime.MaxLinks;
    public bool CanDisconnect => HasLinks || IsReconnecting;

    // --- Transmit permission: microphone denied. Listening always works. ---
    public bool CanTransmit => _runtime.Transmit.CanTransmit;
    public bool IsTransmitBlocked => !CanTransmit;
    public string TransmitBlockedText => _runtime.Transmit.Reason;

    /// <summary>Several nodes are linked and none has been chosen to transmit to (so the PTT key stays inert).</summary>
    public bool NeedsTransmitNode => CanTransmit && HasLinks && _runtime.TransmitNode == null;

    /// <summary>The PTT key works: transmitting is allowed and there is a transmit node (or nothing linked yet).</summary>
    public bool CanKey => CanTransmit && !NeedsTransmitNode;

    public string PttHeadline => !CanTransmit ? "LISTEN ONLY" : NeedsTransmitNode ? "CHOOSE TX NODE" : "PUSH TO TALK";

    public string PttCaption =>
        _runtime.Transmit.Block == TransmitBlock.MicrophoneDenied ? "MIC OFF"
        : !CanTransmit ? "NO TX"
        : NeedsTransmitNode ? "NO TX NODE"
        : _runtime.TransmitNode is { } tx && HasMultipleLinks ? $"TO NODE {tx}"
        : "MIC";

    /// <summary>Tells the user which node the DTMF keypad will send to (the transmit node), or why it can't.</summary>
    public string DtmfTargetText =>
        NeedsTransmitNode ? "Choose a transmit node first. Tones go only to that node."
        : _runtime.TransmitNode is { } tx ? $"Sending to node {tx}"
        : "Connect to a node first. Tones go to the node you transmit to.";

    /// <summary>True when the OS denied the microphone and the platform can show its permission prompt.</summary>
    public bool CanFixMicrophone =>
        _runtime.Transmit.Block == TransmitBlock.MicrophoneDenied && AppServices.MicrophonePermissionRequester != null;

    private void RefreshTransmit()
    {
        OnPropertyChanged(nameof(CanTransmit));
        OnPropertyChanged(nameof(CanKey));
        OnPropertyChanged(nameof(NeedsTransmitNode));
        OnPropertyChanged(nameof(IsTransmitBlocked));
        OnPropertyChanged(nameof(TransmitBlockedText));
        OnPropertyChanged(nameof(PttHeadline));
        OnPropertyChanged(nameof(PttCaption));
        OnPropertyChanged(nameof(DtmfTargetText));
        OnPropertyChanged(nameof(CanFixMicrophone));
    }

    [RelayCommand]
    public void FixMicrophone() => AppServices.MicrophonePermissionRequester?.Invoke();


    // --- Radio Activity & PTT Properties ---
    [ObservableProperty]
    public partial bool IsTransmitting { get; set; }

    partial void OnIsTransmittingChanged(bool value)
    {
        if (value) _ = History.StopPlaybackAsync();
    }

    [ObservableProperty]
    public partial bool IsRemoteKeyed { get; set; }

    [ObservableProperty]
    public partial bool IsToggleMode { get; set; }

    [ObservableProperty]
    public partial string PttModeLabel { get; set; } = "Momentary (Hold)";

    [ObservableProperty]
    public partial string TxDurationDisplay { get; set; } = "00:00";

    [ObservableProperty]
    public partial double TotProgressPercent { get; set; }

    [ObservableProperty]
    public partial double MicAudioLevel { get; set; }

    [ObservableProperty]
    public partial double RxAudioLevel { get; set; }

    // --- Telemetry & Recent Lists ---
    public ObservableCollection<string> ActivityLog { get; } = [];

    /// <summary>The log as one block of text (newest first, as listed) so it can be selected and copied in part.</summary>
    public string LogText => string.Join(Environment.NewLine, ActivityLog);
    public ObservableCollection<FavoriteItem> FavoriteNodes { get; } = [];
    public ObservableCollection<PrivateFavoriteItem> PrivateFavoriteNodes { get; } = [];
    public bool HasFavorites => FavoriteNodes.Count > 0;
    public bool HasPrivateFavorites => PrivateFavoriteNodes.Count > 0;
    public bool HasAnyFavorites => HasFavorites || HasPrivateFavorites;
    public string PrivateNodesButtonText => PrivateFavoriteNodes.Count > 0
        ? $"🔒 Private nodes ({PrivateFavoriteNodes.Count})"
        : "🔒 Private nodes";

    // --- Live ManualNodeAddress.TryParse feedback for the Connect box (§4.9) ---

    [ObservableProperty]
    public partial bool HasTargetPrivatePreview { get; set; }

    [ObservableProperty]
    public partial string TargetPrivatePreviewTitle { get; set; } = "";

    [ObservableProperty]
    public partial string TargetPrivatePreviewSubtitle { get; set; } = "";

    [ObservableProperty]
    public partial bool CanQuickSavePrivateTarget { get; set; }

    [ObservableProperty]
    public partial bool HasTargetIpv6Warning { get; set; }

    [ObservableProperty]
    public partial string TargetIpv6WarningText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConnectError))]
    public partial string ConnectErrorText { get; set; } = "";

    public bool HasConnectError => ConnectErrorText.Length > 0;

    // --- Favourite the node typed in the connect box ---

    /// <summary>True when the node in the connect box is saved as a favourite.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TargetFavoriteGlyph), nameof(TargetFavoriteName))]
    public partial bool TargetIsFavorite { get; set; }

    /// <summary>True when the node/address in the connect box is set to auto-connect on startup.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TargetAutoConnectName), nameof(TargetAutoConnectToolTip))]
    public partial bool TargetIsAutoConnect { get; set; }

    public string TargetAutoConnectName =>
        TargetIsAutoConnect ? "Remove this node from auto-connect on startup" : "Auto-connect this node on startup";

    public string TargetAutoConnectToolTip =>
        TargetIsAutoConnect ? "Auto-connects on startup (tap to turn off)" : "Auto-connect on startup (up to 8)";

    /// <summary>The friendly name being edited for the favourite in the connect box.</summary>
    [ObservableProperty]
    public partial string FavoriteLabelInput { get; set; } = "";

    /// <summary>Inline rename box under the connect row (not a popup, so the Android keyboard cannot cover it).</summary>
    [ObservableProperty]
    public partial bool IsEditingFavoriteLabel { get; set; }

    [RelayCommand]
    public void ToggleEditFavoriteLabel()
    {
        if (!IsEditingFavoriteLabel) RefreshTargetFavorite();   // start from the saved name
        IsEditingFavoriteLabel = !IsEditingFavoriteLabel;
    }

    public string TargetFavoriteGlyph => TargetIsFavorite ? "★" : "☆";
    public string TargetFavoriteName => TargetIsFavorite ? "Remove this node from favorites" : "Add this node to favorites";

    private bool TargetIsValid => NodeSettingsValidator.IsValidNodeNumber(TargetNodeInput?.Trim());

    partial void OnTargetNodeInputChanged(string value) => RefreshTargetFavorite();

    private void RefreshTargetFavorite()
    {
        string raw = TargetNodeInput?.Trim() ?? "";
        ConnectErrorText = "";
        HasTargetPrivatePreview = false;
        TargetPrivatePreviewTitle = "";
        TargetPrivatePreviewSubtitle = "";
        CanQuickSavePrivateTarget = false;
        HasTargetIpv6Warning = false;
        TargetIpv6WarningText = "";

        if (ManualNodeAddress.TryParse(raw, out var parsed, out _) && parsed is { IsPrivate: true })
        {
            var saved = PrivateFavoriteNodes.FirstOrDefault(p =>
                p.Entry.Node == parsed.Node
                && string.Equals(p.Entry.Host, parsed.Host, StringComparison.OrdinalIgnoreCase)
                && p.Entry.Port == parsed.Port);
            TargetIsFavorite = saved != null;
            TargetIsAutoConnect = !parsed.IsIpv6 && IsAutoConnectTarget(parsed.CanonicalInput);
            FavoriteLabelInput = saved?.Entry.Name ?? "";
            IsEditingFavoriteLabel = false;

            if (parsed.IsIpv6)
            {
                HasTargetIpv6Warning = true;
                TargetIpv6WarningText = $"IPv6 parsed ({parsed.DisplayAddress}) — IPv6 dialling is not supported yet.";
            }
            else
            {
                HasTargetPrivatePreview = true;
                TargetPrivatePreviewTitle = parsed.DisplayAddress;
                TargetPrivatePreviewSubtitle = $"Direct dial · port {parsed.Port} · skips AllStarLink directory";
                CanQuickSavePrivateTarget = saved == null;
            }
            return;
        }

        var item = FavoriteNodes.FirstOrDefault(f => f.Node == raw);
        TargetIsFavorite = item != null;
        TargetIsAutoConnect = IsAutoConnectTarget(raw);
        FavoriteLabelInput = item?.Label ?? "";
        IsEditingFavoriteLabel = false;   // a different node was typed: close the rename box
    }

    private bool IsAutoConnectTarget(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string canonical = ManualNodeAddress.TryParse(raw.Trim(), out var parsed, out _) && parsed != null
            ? parsed.CanonicalInput
            : raw.Trim();
        return _runtime.Config.Settings.GetEffectiveAutoConnectNodes()
            .Any(a => string.Equals(a, canonical, StringComparison.OrdinalIgnoreCase));
    }

    private void ToggleAutoConnectNode(string canonicalTarget) => _ = ToggleAutoConnectAsync(canonicalTarget);

    [RelayCommand]
    public async Task ToggleTargetAutoConnectAsync()
    {
        string raw = TargetNodeInput?.Trim() ?? "";
        if (!ManualNodeAddress.TryParse(raw, out var parsed, out var error) || parsed == null)
        {
            ConnectErrorText = error ?? "Enter a valid node number (3 to 7 digits) or private address to auto-connect.";
            return;
        }
        if (parsed.IsIpv6)
        {
            ConnectErrorText = "IPv6 addresses cannot be added to auto-connect yet.";
            return;
        }
        await ToggleAutoConnectAsync(parsed.CanonicalInput);
    }

    /// <summary>Adds or removes a public or private target from the startup auto-connect list (up to 8).</summary>
    public async Task<bool> ToggleAutoConnectAsync(string? rawTarget)
    {
        if (string.IsNullOrWhiteSpace(rawTarget)) return false;
        if (!ManualNodeAddress.TryParse(rawTarget.Trim(), out var parsed, out var parseError) || parsed == null || parsed.IsIpv6)
        {
            ConnectErrorText = parseError ?? "Enter a valid node number or private address.";
            return false;
        }

        var cfg = _runtime.Config;
        if (!cfg.IsComplete || cfg.Password == null)
        {
            LogActivity("[ERROR] Finish your Settings before saving auto-connect nodes.");
            return false;
        }

        string canonical = parsed.CanonicalInput;
        var list = cfg.Settings.GetEffectiveAutoConnectNodes().ToList();
        int existing = list.FindIndex(a => string.Equals(a, canonical, StringComparison.OrdinalIgnoreCase));
        bool added;
        if (existing >= 0)
        {
            list.RemoveAt(existing);
            added = false;
        }
        else
        {
            if (list.Count >= NodeRuntime.MaxLinks)
            {
                string msg = $"You can auto-connect up to {NodeRuntime.MaxLinks} nodes on startup.";
                ConnectErrorText = msg;
                LogActivity($"[ERROR] {msg}");
                return false;
            }
            list.Add(canonical);
            added = true;
        }

        try
        {
            var result = await _runtime.ConfigService.SaveAsync(
                cfg.Settings with { AutoConnectNodes = list, DefaultTargetNode = "" }, cfg.Password);
            if (result.Success)
            {
                ConnectErrorText = "";
                LogActivity(added
                    ? $"Node {parsed.Node} will auto-connect on startup ({list.Count} / {NodeRuntime.MaxLinks})."
                    : $"Node {parsed.Node} removed from startup auto-connect.");
            }
            return result.Success;
        }
        catch (Exception ex)
        {
            LogActivity($"[ERROR] Could not save auto-connect nodes: {ex.Message}");
            return false;
        }
    }

    [RelayCommand]
    public async Task ToggleTargetFavoriteAsync()
    {
        string raw = TargetNodeInput?.Trim() ?? "";
        if (ManualNodeAddress.TryParse(raw, out var parsed, out _) && parsed is { IsPrivate: true })
        {
            var saved = PrivateFavoriteNodes.FirstOrDefault(p =>
                p.Entry.Node == parsed.Node
                && string.Equals(p.Entry.Host, parsed.Host, StringComparison.OrdinalIgnoreCase)
                && p.Entry.Port == parsed.Port);
            if (saved != null)
            {
                await RemovePrivateNodeEntryAsync(saved.Entry);
            }
            else
            {
                PrivateNodes.OpenAdd(parsed);
                IsPrivateNodesOpen = true;
            }
            return;
        }

        string node = raw;
        if (!NodeSettingsValidator.IsValidNodeNumber(node))
        {
            LogActivity("[ERROR] Enter a valid node number (3 to 7 digits) or private address to save it.");
            return;
        }

        bool want = !TargetIsFavorite;
        string? label = null;
        if (want)
        {
            label = FavoriteLabelInput;
            if (string.IsNullOrWhiteSpace(label))
            {
                var info = _runtime.Connections.FirstOrDefault(c => c.Node == node)?.Info;
                label = SuggestLabel(node) ?? (info == null ? null
                    : info.Description.Trim().Length > 0 ? info.Description.Trim() : info.Callsign.Trim());
            }
        }
        if (await UpdateFavoriteAsync(node, want, label))
            LogActivity(want ? $"Node {node} added to favorites." : $"Node {node} removed from favorites.");
    }

    /// <summary>Removes a favourite chip (right-click / long-press menu).</summary>
    [RelayCommand]
    public async Task RemoveFavoriteAsync(string? node)
    {
        if (string.IsNullOrEmpty(node)) return;
        if (await UpdateFavoriteAsync(node, favorite: false, label: null))
            LogActivity($"Node {node} removed from favorites.");
    }

    /// <summary>Saves the name typed for the favourite in the connect box (adding it as a favourite if it is not one yet).</summary>
    [RelayCommand]
    public async Task SaveFavoriteLabelAsync()
    {
        string node = TargetNodeInput?.Trim() ?? "";
        if (!NodeSettingsValidator.IsValidNodeNumber(node)) return;
        IsEditingFavoriteLabel = false;
        if (await UpdateFavoriteAsync(node, favorite: true, FavoriteLabelInput))
            LogActivity($"Saved favorite {node}{(FavoriteLabelInput.Trim().Length > 0 ? $" as \"{FavoriteLabelInput.Trim()}\"" : "")}.");
    }

    // --- Reordering favourites by dragging (the view moves items live, then saves once on drop) ---

    /// <summary>Moves a favourite in the on-screen list only; <see cref="SaveFavoriteOrderAsync"/> persists it.</summary>
    public void MoveFavorite(int from, int to)
    {
        if (from == to || from < 0 || to < 0 || from >= FavoriteNodes.Count || to >= FavoriteNodes.Count) return;
        FavoriteNodes.Move(from, to);
    }

    /// <summary>Saves the order the favourites are currently shown in (names are unchanged).</summary>
    public async Task SaveFavoriteOrderAsync()
    {
        var cfg = _runtime.Config;
        if (!cfg.IsComplete || cfg.Password == null) return;

        var order = FavoriteNodes.Select(f => f.Node).ToList();
        if (order.SequenceEqual(cfg.Settings.FavoriteNodes)) return;

        try
        {
            await _runtime.ConfigService.SaveAsync(cfg.Settings with { FavoriteNodes = order }, cfg.Password);
        }
        catch (Exception ex)
        {
            LogActivity($"[ERROR] Could not save favorite order: {ex.Message}");
        }
    }

    // --- Audio route (phone earpiece / speaker), where the platform can switch it ---

    public bool CanSwitchSpeaker => AppServices.SpeakerphoneSetter != null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpeakerButtonText), nameof(SpeakerChipText))]
    public partial bool IsSpeakerOn { get; set; }

    /// <summary>Short two-line label for the chip beside the PTT key.</summary>
    public string SpeakerChipText => IsSpeakerOn ? "🔊" + Environment.NewLine + "Speaker" : "📞" + Environment.NewLine + "Phone";

    public string SpeakerButtonText => IsSpeakerOn ? "🔊 Speaker — tap for phone" : "📞 Phone — tap for speaker";

    [RelayCommand]
    public void ToggleSpeaker()
    {
        var setter = AppServices.SpeakerphoneSetter;
        if (setter == null) return;

        bool want = !IsSpeakerOn;
        if (setter(want))
        {
            IsSpeakerOn = want;
            LogActivity(want ? "Audio: loudspeaker." : "Audio: phone earpiece / headset.");
        }
        else
        {
            LogActivity("[ERROR] Could not switch the audio output.");
        }
    }

    /// <summary>The event log as plain text, oldest line first (for the clipboard).</summary>
    public string GetLogText() => string.Join(Environment.NewLine, ActivityLog.Reverse());

    public void NoteLogCopied() => LogActivity($"Event log copied ({ActivityLog.Count} lines).");

    /// <summary>Keys of the DTMF pad in display order (3 columns).</summary>
    public string[] DtmfKeys { get; } = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "*", "0", "#"];

    /// <summary>"elapsed / limit" for the transmit time-out timer, using the configured limit.</summary>
    [ObservableProperty]
    public partial string TotCounterText { get; set; } = "00:00 / 03:00";

    private TimeSpan TotLimit =>
        TxLink?.Ptt.TimeOutTimerLimit ?? TimeSpan.FromSeconds(_runtime.Config.Settings.TimeOutTimerSeconds);

    private static string FormatTot(TimeSpan elapsed, TimeSpan limit) =>
        $"{(int)elapsed.TotalMinutes:D2}:{elapsed.Seconds:D2} / {(int)limit.TotalMinutes:D2}:{limit.Seconds:D2}";

    // --- Optional station-ID reminder (shows a prompt only; transmits nothing) ---
    private readonly IdReminder _idReminder = new();

    [ObservableProperty]
    public partial bool IsIdReminderDue { get; set; }

    /// <summary>Raised on the UI thread when the reminder becomes due (heads may post a notification).</summary>
    public event Action? IdReminderDue;

    [RelayCommand]
    public void AcknowledgeId()
    {
        _idReminder.Acknowledge(transmitting: IsTransmitting);
        LogActivity("Station ID acknowledged.");
    }

    private void OnIdReminderDueChanged(bool due) => OnUi(() =>
    {
        IsIdReminderDue = due;
        AppServices.IdReminderNotifier?.Invoke(due);
        if (due)
        {
            LogActivity($"[ID] {IdReminderText}");
            IdReminderDue?.Invoke();
        }
    });

    /// <summary>Uses the application-wide runtime (see <see cref="AppServices"/>).</summary>
    public MainViewModel() : this(AppServices.Runtime, null, AppServices.Cast) { }

    public MainViewModel(
        NodeRuntime runtime,
        NodeDirectory? directory = null,
        NodeX.Core.Cast.CastSessionManager? castManager = null,
        KeyedNodes? keyedNodes = null)
    {
        _runtime = runtime;
        // Only the real app asks the stats site; a view model built around another runtime stays offline.
        _keyedNodes = keyedNodes ?? (ReferenceEquals(runtime, AppServices.Runtime) ? AppServices.KeyedNodes : null);
        _castManager = castManager ?? (ReferenceEquals(runtime, AppServices.Runtime)
            ? AppServices.Cast
            : new NodeX.Core.Cast.CastSessionManager(runtime));
        _idReminder.DueChanged += OnIdReminderDueChanged;
        _acknowledgeId = () => OnUi(AcknowledgeId);
        AppServices.AcknowledgeIdHandler = _acknowledgeId;
        AppServices.HardwarePtt.Pressed += OnHardwarePtt;
        AppServices.DeepLinkReceived += OnDeepLinkReceived;
        AppServices.ScreenResumed += OnScreenResumed;
        HookBle();

        Cast = new CastViewModel(runtime, _castManager);
        Cast.Closed += () => IsCastOpen = false;
        Cast.OpenSettingsRequested += () =>
        {
            IsCastOpen = false;
            _ = OpenSettingsAsync();
        };
        Cast.StateChanged += OnCastStateChanged;
        _castManager.Notice += OnCastNotice;

        History = new AudioHistoryViewModel(
            isRecordingEnabled: () => _runtime.Config.Settings.SaveAudioHistory);
        History.Closed += () => IsHistoryOpen = false;

        PrivateNodes = new PrivateNodesViewModel(
            runtime,
            SavePrivateNodeEntryAsync,
            RemovePrivateNodeEntryAsync);
        PrivateNodes.Closed += () => IsPrivateNodesOpen = false;
        PrivateNodes.ConnectRequested += (addr, name) =>
        {
            IsPrivateNodesOpen = false;
            _ = ConnectPrivateAsync(addr, name);
        };

        Search = new NodeSearchViewModel(
            directory ?? AppServices.Directory,
            () => FavoriteNodes.Select(f => f.Node).ToList(),
            SetFavoriteAsync);
        Search.Closed += () => IsSearchOpen = false;
        Search.NodeChosen += node =>
        {
            IsSearchOpen = false;
            _ = ConnectToAsync(node);   // "Use" dials straight away
        };

        Settings = new SettingsViewModel(runtime.ConfigService);
        Settings.Saved += OnSettingsSaved;
        Settings.Cancelled += () => IsSettingsOpen = false;
        Settings.ManagePrivateNodesRequested += () =>
        {
            IsSettingsOpen = false;
            OpenPrivateNodes();
        };

        runtime.RegistrationChanged += OnRegistrationChanged;
        runtime.LocalStationChanged += OnLocalStationChanged;
        runtime.LinkAdded += OnRuntimeLinkAdded;
        runtime.LinkRemoved += OnRuntimeLinkRemoved;
        runtime.ConnectionsChanged += OnConnectionsChanged;
        runtime.LinkActivityChanged += OnRuntimeLinkActivityChanged;
        runtime.ErrorOccurred += OnRuntimeError;
        runtime.Notice += LogActivity;
        runtime.ReconnectChanged += OnRuntimeReconnect;
        runtime.ConfigService.Changed += OnRuntimeConfigChanged;
        runtime.Transmit.Changed += OnTransmitChanged;
        // The OS audio route is reset when nothing is linked any more, so the button must say "phone" again.
        // When a link comes up, start on the loudspeaker if the user chose that as the default.
        runtime.LinkActiveChanged += OnLinkActiveChanged;

        ActivityLog.CollectionChanged += (_, _) => OnPropertyChanged(nameof(LogText));

        ApplyConfig(runtime.Config);
        ApplyRegistration();
    }

    private void OnRegistrationChanged() => OnUi(ApplyRegistration);
    private void OnScreenResumed() => OnUi(() => SetForeground(true));
    private void OnLocalStationChanged() => OnUi(ApplyLocalStation);
    private void OnCastNotice(string message) => LogActivity($"[CAST] {message}");
    private void OnCastStateChanged()
    {
        OnPropertyChanged(nameof(IsCasting));
        OnPropertyChanged(nameof(CastAutomationName));
        OnPropertyChanged(nameof(CastToolTip));
    }
    private void OnRuntimeLinkAdded(NodeLink link) => OnUi(() => AttachLink(link));
    private void OnRuntimeLinkRemoved(NodeLink link) => OnUi(() => DetachLink(link));
    private void OnConnectionsChanged() => OnUi(RefreshLinks);
    private void OnRuntimeError(string message) => LogActivity($"[ERROR] {message}");
    private void OnRuntimeReconnect(ReconnectStatus status) => OnUi(() => ApplyReconnect(status));
    private void OnRuntimeConfigChanged(NodeConfig config) => OnUi(() => ApplyConfig(config));
    private void OnTransmitChanged() => OnUi(RefreshTransmit);
    private void OnLinkActiveChanged(bool active, string? node) => OnUi(() =>
    {
        if (!active)
        {
            if (_runtime.Background.IsLinked || _runtime.Connections.Count > 0) return;
            _wasLinkActive = false;
            IsSpeakerOn = false;
            return;
        }
        if (_wasLinkActive) return;
        _wasLinkActive = true;
        if (_runtime.Config.Settings.DefaultToSpeaker && AppServices.SpeakerphoneSetter is { } setter && setter(true))
        {
            IsSpeakerOn = true;
            LogActivity("Audio: loudspeaker (default).");
        }
    });

    /// <summary>
    /// Battery: the 100 ms meter/timer refresh is only useful while the screen is showing. Mobile heads call
    /// this from the app's activated/deactivated events; the link, audio and reconnect logic are unaffected.
    /// </summary>
    public void SetForeground(bool foreground)
    {
        _isForeground = foreground;
        if (foreground)
        {
            // Coming back after a while: the OS may have throttled us, so re-register now instead of waiting
            // for the next beat (a lapsed registration costs minutes before nodes will accept our link).
            if (_backgroundedAt is { } since && DateTime.UtcNow - since > TimeSpan.FromSeconds(30))
                _runtime.NotifyResumed();
            _backgroundedAt = null;
            if (_needsLinkReorder)
            {
                _needsLinkReorder = false;
                ReorderLinkItems(_runtime.Connections);
            }
        }
        else
        {
            _backgroundedAt ??= DateTime.UtcNow;
        }

        if (_timer == null) return;
        if (foreground)
        {
            _timer.Start();
            _ageTimer?.Start();
            _activityTimer?.Start();
            RefreshLastHeardAges();   // the screen may have been off for minutes
            _ = RefreshFavoriteActivityAsync();
            OnUiTimerTick();
        }
        else
        {
            // Nothing on screen to update. The ages are refreshed at once on the way back (above), so the
            // 1 s age timer has no reason to keep waking the app in the background either.
            _timer.Stop();
            _ageTimer?.Stop();
            _activityTimer?.Stop();
        }
    }

    /// <summary>Marks the favourites that are in use. Does nothing (and asks nothing) with no public favourites.</summary>
    internal async Task RefreshFavoriteActivityAsync()
    {
        if (_keyedNodes == null || FavoriteNodes.Count == 0) return;
        await _keyedNodes.RefreshAsync();
        OnUi(MarkActiveFavorites);
    }

    private void MarkActiveFavorites()
    {
        foreach (var item in FavoriteNodes)
            item.IsActive = _keyedNodes?.IsActive(item.Node) == true;
    }

    /// <summary>Starts the runtime (loads settings, registers) and opens Settings on first run.</summary>
    public async Task InitializeAsync()
    {
        _timer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => OnUiTimerTick());
        _timer.Start();
        _ageTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, (_, _) => RefreshLastHeardAges());
        _ageTimer.Start();
        _activityTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(60), DispatcherPriority.Background, (_, _) => _ = RefreshFavoriteActivityAsync());
        _activityTimer.Start();

        try
        {
            await _runtime.StartAsync();
            OnUi(() =>
            {
                ApplyConfig(_runtime.Config);
                ApplyRegistration();
            });

            if (!_runtime.Config.IsComplete)
            {
                LogActivity("Welcome to NodeX. Enter your AllStarLink node number and node password in Settings to get started.");
                await OpenSettingsAsync();
            }
            else
            {
                LogActivity($"NodeX ready. Station: {StationDisplayText}.");
            }

            if (AppServices.ConsumePendingDeepLink() is { } pendingLink)
                OnUi(() => OpenDeepLink(pendingLink));
        }
        catch (Exception ex)
        {
            LogActivity($"[ERROR] Startup failed: {ex.Message}");
        }
    }

    // --- Commands ---

    [RelayCommand]
    public async Task OpenSettingsAsync()
    {
        await Settings.LoadAsync();
        IsSettingsOpen = true;
    }

    /// <summary>Puts <paramref name="node"/> in the connect box and dials it (favourite tapped, or "Use" in Find a node).</summary>
    private async Task ConnectToAsync(string node)
    {
        TargetNodeInput = node;
        if (LinkItems.Any(l => l.Node == node && l.IsConnected))
        {
            LogActivity($"Already connected to node {node}.");
            return;
        }
        await ConnectNodeAsync();
    }

    [RelayCommand]
    public async Task ConnectNodeAsync()
    {
        ConnectErrorText = "";
        if (!_runtime.Config.IsComplete)
        {
            LogActivity("[ERROR] Finish your Settings (node number and password) before connecting.");
            await OpenSettingsAsync();
            return;
        }

        string raw = TargetNodeInput?.Trim() ?? "";
        if (!ManualNodeAddress.TryParse(raw, out var parsed, out string? parseError) || parsed == null)
        {
            string msg = parseError ?? "Please enter a valid target node number (3 to 7 digits) or private address.";
            ConnectErrorText = msg;
            LogActivity($"[ERROR] {msg}");
            return;
        }

        if (parsed.IsPrivate)
        {
            string? savedName = PrivateFavoriteNodes
                .FirstOrDefault(p => p.Entry.Node == parsed.Node
                                     && string.Equals(p.Entry.Host, parsed.Host, StringComparison.OrdinalIgnoreCase)
                                     && p.Entry.Port == parsed.Port)
                ?.Entry.Name;
            await ConnectPrivateAsync(parsed, savedName);
            return;
        }

        string target = parsed.Node;
        bool alreadyLinked = _runtime.Connections.Any(c => c.Node == target);
        var savedPrivates = _runtime.Config.Settings.PrivateNodes?
            .Where(p => p.Node == target)
            .ToList() ?? [];
        if (!alreadyLinked && !IsFavoriteNode(target) && savedPrivates.Count == 1)
        {
            await ConnectPrivateAsync(savedPrivates[0].ToManualAddress(), savedPrivates[0].Name);
            return;
        }
        try
        {
            LogActivity($"Resolving node {target}...");
            var info = await _runtime.ConnectAsync(target);
            if (info == null)
            {
                LogActivity($"[ERROR] Unable to resolve node {target} via the ASL directory or DNS.");
                return;
            }

            LogActivity($"Connecting to {info.NodeNumber} at {info.EndPoint}...");
        }
        catch (OperationCanceledException)
        {
            // Hung up before the call started (for example while resolving the node): not an error.
            LogActivity($"Connect to node {target} cancelled.");
        }
        catch (Exception ex)
        {
            ConnectErrorText = ex.Message;
            LogActivity($"[ERROR] Connection failed: {ex.Message}");
        }
    }

    public async Task ConnectPrivateAsync(ManualNodeAddress address, string? name = null)
    {
        ConnectErrorText = "";
        if (!_runtime.Config.IsComplete)
        {
            LogActivity("[ERROR] Finish your Settings (node number and password) before connecting.");
            await OpenSettingsAsync();
            return;
        }

        TargetNodeInput = address.Node;
        try
        {
            LogActivity($"Resolving private node {address.Node}...");
            var info = await _runtime.ConnectAsync(address, name);
            if (info == null)
            {
                ConnectErrorText = $"Could not resolve private node {address.Node}.";
                return;
            }

            LogActivity($"Connecting to private node {address.Node}...");
        }
        catch (OperationCanceledException)
        {
            LogActivity($"Connect to private node {address.Node} cancelled.");
        }
        catch (Exception ex)
        {
            ConnectErrorText = ex.Message;
            LogActivity($"[ERROR] {ex.Message}");
        }
    }

    [RelayCommand]
    public async Task SelectPrivateFavoriteAsync(PrivateNodeEntry? entry)
    {
        if (entry == null) return;
        await ConnectPrivateAsync(entry.ToManualAddress(), entry.Name);
    }

    [RelayCommand]
    public void EditPrivateFavorite(PrivateNodeEntry? entry)
    {
        if (entry == null) return;
        PrivateNodes.OpenEdit(entry);
        IsPrivateNodesOpen = true;
    }

    [RelayCommand]
    public async Task RemovePrivateFavoriteAsync(PrivateNodeEntry? entry)
    {
        if (entry == null) return;
        await RemovePrivateNodeEntryAsync(entry);
    }

    /// <summary>
    /// UI button handler: hangs up immediately when only one link is up, or shows an inline confirmation prompt
    /// when multiple links are up so a stray tap doesn't drop every link at once.
    /// </summary>
    [RelayCommand]
    public async Task RequestDisconnectNodeAsync()
    {
        if (HasMultipleLinks && !IsConfirmingDisconnectAll)
        {
            IsConfirmingDisconnectAll = true;
            return;
        }

        IsConfirmingDisconnectAll = false;
        await DisconnectNodeAsync();
    }

    [RelayCommand]
    public void CancelDisconnectAll() => IsConfirmingDisconnectAll = false;

    /// <summary>Hangs up every linked node.</summary>
    [RelayCommand]
    public async Task DisconnectNodeAsync()
    {
        IsConfirmingDisconnectAll = false;
        try
        {
            LogActivity(HasMultipleLinks ? "Disconnecting from all nodes..." : "Disconnecting from remote node...");
            await _runtime.DisconnectAsync();
        }
        catch (Exception ex)
        {
            LogActivity($"[ERROR] Disconnect error: {ex.Message}");
        }
    }

    private async void DisconnectOne(string node)
    {
        try
        {
            LogActivity($"Disconnecting from node {node}...");
            await _runtime.DisconnectAsync(node);
        }
        catch (Exception ex)
        {
            LogActivity($"[ERROR] Disconnect error: {ex.Message}");
        }
    }

    private void SelectTransmitNode(string node) => _runtime.SetTransmitNode(node);

    private void ToggleMuteNode(string node)
    {
        bool muted = LinkItems.FirstOrDefault(l => l.Node == node)?.IsMuted ?? false;
        _runtime.SetMuted(node, !muted);
        LogActivity(muted ? $"Node {node} audio on." : $"Node {node} muted (still linked).");
    }

    [RelayCommand]
    public async Task PttDownAsync()
    {
        if (!IsToggleMode && TxLink is { } link) await link.Ptt.HandleUiPttAsync(true);
    }

    [RelayCommand]
    public async Task PttUpAsync()
    {
        if (!IsToggleMode && TxLink is { } link) await link.Ptt.HandleUiPttAsync(false);
    }

    [RelayCommand]
    public async Task TogglePttClickAsync()
    {
        if (IsToggleMode && TxLink is { } link) await link.Ptt.HandleUiPttAsync(true);
    }

    /// <summary>Desktop Spacebar PTT: works in both Momentary (hold Space) and Toggle (tap Space) modes.</summary>
    public async Task HandleSpacebarPttAsync(bool pressed)
    {
        if (TxLink is not { } link) return;
        // A panel opening or a permission change between key-down and key-up must never swallow the release.
        if (pressed && (IsSettingsOpen || IsSearchOpen || IsPrivateNodesOpen || IsHistoryOpen || !CanKey)) return;
        await link.Ptt.HandleUiPttAsync(pressed);
    }

    /// <summary>A mapped phone button went down or up (Android volume key, headset button...).</summary>
    private void OnHardwarePtt(bool pressed)
    {
        var link = TxLink;
        if (link == null) return;
        _ = link.Ptt.HandleButtonAsync(pressed, PttSource.MediaKey);
    }

    // The BLE manager is process-wide. If this view model is ever recreated the old copy must stop listening, or both
    // would handle one press (in Toggle mode that flips the key twice and cancels out).
    private static Action? s_unhookBle;
    private static readonly object BleHookGate = new();

    private void HookBle()
    {
        var ble = AppServices.BlePtt;
        Action<bool, string> lost = (connected, _) => { if (!connected) UnkeyBle(); };
        Action status = () => OnUi(ApplyBleStatus);
        Action<string> notice = msg => LogActivity(msg);

        lock (BleHookGate)
        {
            s_unhookBle?.Invoke();
            ble.PttStateChanged += OnBlePtt;
            ble.ConnectionStateChanged += lost;
            ble.StatusChanged += status;
            ble.Notice += notice;
            s_unhookBle = _unhookBle = () =>
            {
                ble.PttStateChanged -= OnBlePtt;
                ble.ConnectionStateChanged -= lost;
                ble.StatusChanged -= status;
                ble.Notice -= notice;
            };
        }
    }

    /// <summary>The BLE PTT button went down or up. Keys only the transmit link, like every other PTT source.</summary>
    private void OnBlePtt(bool pressed)
    {
        var link = TxLink;
        if (link == null) return;
        var borrow = AppServices.ButtonMicBorrower;
        string name = AppServices.BlePtt.Profile?.DeviceName ?? "";
        // Called directly so presses and releases keep their order; the head's microphone switch runs off this thread.
        _ = ButtonTransmit.HandleAsync(link.Ptt, pressed, PttSource.BluetoothBle,
            borrow == null ? null : () => Task.Run(() => borrow(name)), AppServices.ButtonCue);
    }

    /// <summary>The button dropped out: release anything it keyed (Toggle mode would otherwise ignore the release).</summary>
    private void UnkeyBle()
    {
        _ = ButtonTransmit.ReleaseAsync(_runtime);
    }

    private void ApplyBleStatus()
    {
        var ble = AppServices.BlePtt;
        BleStatusText = ble.StatusText;
        IsBleConnected = ble.IsConnected;
    }

    private bool _applyingConfig;
    private System.Threading.CancellationTokenSource? _gainSaveCts;
    private int _pendingGainSaveCount;
    private System.Threading.CancellationTokenSource? _sortSaveCts;
    private int _pendingSortSaveCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RxGainDisplay))]
    public partial double RxGain { get; set; } = 1.0;

    public string RxGainDisplay => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"{RxAudioProcessor.SanitizeGain((float)RxGain):0.0}×");

    [ObservableProperty]
    public partial bool RxAutoLevel { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TxAutoActive))]
    public partial bool MicProcessing { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TxAutoActive))]
    public partial bool TxAutoLevel { get; set; } = true;

    /// <summary>Whether the transmit level is really being adjusted: needs voice clean-up as well.</summary>
    public bool TxAutoActive => MicProcessing && TxAutoLevel;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MicGainDisplay))]
    public partial double MicGain { get; set; } = 1.0;

    public string MicGainDisplay => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"{NodeAudioEngine.SanitizeMicGain((float)MicGain):0.0}×");

    partial void OnRxGainChanged(double value)
    {
        if (_applyingConfig || _disposed) return;
        float gain = RxAudioProcessor.SanitizeGain((float)value);
        _runtime.SetLiveRxAudio(gain, RxAutoLevel);
        ScheduleSaveAudioGains(debounceMs: 350);
    }

    partial void OnMicGainChanged(double value)
    {
        if (_applyingConfig || _disposed) return;
        float gain = NodeAudioEngine.SanitizeMicGain((float)value);
        _runtime.SetLiveMicGain(gain);
        ScheduleSaveAudioGains(debounceMs: 350);
    }

    [RelayCommand]
    public void ToggleRxAutoLevel()
    {
        RxAutoLevel = !RxAutoLevel;
        float gain = RxAudioProcessor.SanitizeGain((float)RxGain);
        _runtime.SetLiveRxAudio(gain, RxAutoLevel);
        ScheduleSaveAudioGains(debounceMs: 0);
    }

    [RelayCommand]
    public void ToggleTxAutoLevel()
    {
        if (TxAutoActive)
        {
            TxAutoLevel = false;
        }
        else
        {
            // Automatic level is part of the voice clean-up, so asking for it turns that on too.
            MicProcessing = true;
            TxAutoLevel = true;
        }
        _runtime.SetLiveTxAudio(MicProcessing, TxAutoLevel);
        ScheduleSaveAudioGains(debounceMs: 0);
    }

    private void ScheduleSaveAudioGains(int debounceMs)
    {
        _gainSaveCts?.Cancel();
        _gainSaveCts?.Dispose();
        var cts = _gainSaveCts = new System.Threading.CancellationTokenSource();

        var cfg = _runtime.Config;
        if (!cfg.IsComplete || cfg.Password == null) return;

        int ticket = System.Threading.Interlocked.Increment(ref _pendingGainSaveCount);
        _ = SaveDeferredSettingsAsync(
            debounceMs,
            s => Math.Abs(s.RxGain - _runtime.LiveRxGain) >= 0.001f
                || s.RxAutoLevel != _runtime.LiveRxAutoLevel
                || s.MicProcessing != _runtime.LiveMicProcessing
                || s.TxAutoLevel != _runtime.LiveTxAutoLevel
                || Math.Abs(s.MicGain - _runtime.LiveMicGain) >= 0.001f,
            s => s with
            {
                RxGain = _runtime.LiveRxGain,
                RxAutoLevel = _runtime.LiveRxAutoLevel,
                MicProcessing = _runtime.LiveMicProcessing,
                TxAutoLevel = _runtime.LiveTxAutoLevel,
                MicGain = _runtime.LiveMicGain
            },
            () =>
            {
                if (System.Threading.Volatile.Read(ref _pendingGainSaveCount) == ticket)
                    System.Threading.Volatile.Write(ref _pendingGainSaveCount, 0);
            },
            "audio gain",
            cts.Token);
    }

    private void ScheduleSaveLinkSort()
    {
        _sortSaveCts?.Cancel();
        _sortSaveCts?.Dispose();
        var cts = _sortSaveCts = new System.Threading.CancellationTokenSource();

        var cfg = _runtime.Config;
        if (!cfg.IsComplete || cfg.Password == null) return;

        int ticket = System.Threading.Interlocked.Increment(ref _pendingSortSaveCount);
        bool sortByActivity = SortLinksByActivity;
        _ = SaveDeferredSettingsAsync(
            debounceMs: 0,
            s => s.SortLinksByActivity != sortByActivity,
            s => s with { SortLinksByActivity = sortByActivity },
            () =>
            {
                if (System.Threading.Volatile.Read(ref _pendingSortSaveCount) == ticket)
                    System.Threading.Volatile.Write(ref _pendingSortSaveCount, 0);
            },
            "link sort order",
            cts.Token);
    }

    private async Task SaveDeferredSettingsAsync(
        int debounceMs,
        Func<NodeSettings, bool> hasChanges,
        Func<NodeSettings, NodeSettings> apply,
        Action clearTicket,
        string failureSubject,
        System.Threading.CancellationToken ct)
    {
        try
        {
            if (debounceMs > 0) await Task.Delay(debounceMs, ct);
            if (ct.IsCancellationRequested || _disposed) return;

            var cfg = _runtime.Config;
            if (!cfg.IsComplete || cfg.Password == null) return;
            if (!hasChanges(cfg.Settings)) return;

            await _runtime.ConfigService.SaveAsync(apply(cfg.Settings), cfg.Password, ct);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { }
        catch (Exception ex)
        {
            LogActivity($"[ERROR] Could not save {failureSubject}: {ex.Message}");
        }
        finally
        {
            clearTicket();
        }
    }

    [RelayCommand]
    public void TogglePttMode()
    {
        IsToggleMode = !IsToggleMode;
        foreach (var link in _runtime.Links)
            link.Ptt.Mode = IsToggleMode ? PttMode.Toggle : PttMode.Momentary;
        PttModeLabel = IsToggleMode ? "Toggle (Click)" : "Momentary (Hold)";
        LogActivity($"PTT Mode switched to: {PttModeLabel}");
    }

    [RelayCommand]
    public async Task SendDtmfDigitAsync(string digit)
    {
        if (string.IsNullOrEmpty(digit)) return;
        await SendDtmfSequenceAsync(digit);
    }

    /// <summary>AllStarLink function shortcuts: "link" = *3&lt;node&gt;, "unlink" = *1&lt;node&gt;, "status" = *70.</summary>
    [RelayCommand]
    public async Task SendDtmfMacroAsync(string macro)
    {
        string target = ManualNodeAddress.TryParse(TargetNodeInput, out var parsed, out _) && parsed != null
            ? parsed.Node
            : TargetNodeInput?.Trim() ?? "";
        string? sequence = macro switch
        {
            "link" when NodeSettingsValidator.IsValidNodeNumber(target) => "*3" + target,
            "unlink" when NodeSettingsValidator.IsValidNodeNumber(target) => "*1" + target,
            "status" => "*70",
            _ => null
        };

        if (sequence == null)
        {
            LogActivity("[ERROR] Enter the node number to link or unlink in the Connect box first.");
            return;
        }

        await SendDtmfSequenceAsync(sequence);
    }

    private async Task SendDtmfSequenceAsync(string sequence)
    {
        // DTMF commands act on the node you are talking to, so they go to the transmit node only.
        var link = TxLink;
        if (link == null || !IsConnected)
        {
            LogActivity(HasLinks && _runtime.TransmitNode == null
                ? "[DTMF] Choose a transmit node first (commands go to that node)."
                : "[DTMF] Not connected.");
            return;
        }

        LogActivity($"[DTMF] Sending '{sequence}' to node {link.Target.NodeNumber}");
        foreach (char c in sequence)
        {
            await link.Session.SendDtmfAsync(c);
            await Task.Delay(120);   // let the far end decode each tone before the next one
        }
    }

    [RelayCommand]
    public async Task SelectFavoriteNodeAsync(string node)
    {
        if (!string.IsNullOrEmpty(node)) await ConnectToAsync(node);
    }

    [RelayCommand]
    public void ClearLog() => ActivityLog.Clear();

    // --- Settings / registration / link plumbing (UI thread) ---

    private void OnSettingsSaved()
    {
        IsSettingsOpen = false;
        LogActivity("Settings saved.");
    }

    private void ApplyConfig(NodeConfig cfg)
    {
        var s = cfg.Settings;
        _idReminder.Configure(s.IdReminderEnabled, TimeSpan.FromMinutes(s.IdReminderMinutes));
        LocalNodeNumber = s.NodeNumber.Length > 0 ? s.NodeNumber : NotSet;
        ApplyLocalStation();
        RefreshTransmit();

        var autoConnect = s.GetEffectiveAutoConnectNodes();
        var autoSet = new HashSet<string>(autoConnect, StringComparer.OrdinalIgnoreCase);

        FavoriteNodes.Clear();
        foreach (string node in s.FavoriteNodes)
            FavoriteNodes.Add(new FavoriteItem(node, s.FavoriteLabels.TryGetValue(node, out var label) ? label : "", autoSet.Contains(node)));
        PrivateFavoriteNodes.Clear();
        foreach (var priv in s.PrivateNodes ?? [])
            PrivateFavoriteNodes.Add(new PrivateFavoriteItem(priv, autoSet.Contains(priv.CanonicalInput)));
        MarkActiveFavorites();
        _ = _activityTimer != null ? RefreshFavoriteActivityAsync() : Task.CompletedTask;
        OnPropertyChanged(nameof(HasFavorites));
        OnPropertyChanged(nameof(HasPrivateFavorites));
        OnPropertyChanged(nameof(HasAnyFavorites));
        OnPropertyChanged(nameof(PrivateNodesButtonText));
        PrivateNodes.ReloadFromConfig();
        AppServices.AudioHistory.MaxClips = s.AudioHistoryMaxClips;
        History.RefreshFromSettings();
        if (!IsTransmitting) TotCounterText = FormatTot(TimeSpan.Zero, TotLimit);

        if (string.IsNullOrWhiteSpace(TargetNodeInput) && autoConnect.Count > 0)
        {
            TargetNodeInput = ManualNodeAddress.TryParse(autoConnect[0], out var firstAddr, out _) && firstAddr != null
                ? firstAddr.Node
                : autoConnect[0];
        }
        RefreshTargetFavorite();

        AppServices.HardwarePtt.MappedKey = s.HardwarePttKey;
        AppServices.BlePtt.SetProfile(s.GetBlePttProfile());
        ApplyBleStatus();

        if (_watches.Count == 0)
        {
            IsToggleMode = s.TogglePtt;
            PttModeLabel = IsToggleMode ? "Toggle (Click)" : "Momentary (Hold)";
        }

        if (System.Threading.Volatile.Read(ref _pendingGainSaveCount) == 0)
        {
            _applyingConfig = true;
            try
            {
                RxGain = RxAudioProcessor.SanitizeGain(s.RxGain);
                RxAutoLevel = s.RxAutoLevel;
                MicProcessing = s.MicProcessing;
                TxAutoLevel = s.TxAutoLevel;
                MicGain = NodeAudioEngine.SanitizeMicGain(s.MicGain);
            }
            finally
            {
                _applyingConfig = false;
            }
        }

        if (System.Threading.Volatile.Read(ref _pendingSortSaveCount) == 0)
            SortLinksByActivity = s.SortLinksByActivity;

        RefreshLinks();   // favourite names appear in the link rows
    }

    private void ApplyLocalStation()
    {
        StationDisplayText = _runtime.LocalStationDisplay;
        OnPropertyChanged(nameof(IdReminderText));
        Settings.SetLocalStation(_runtime.LocalStation);
    }

    private void ApplyRegistration()
    {
        IsAslRegistered = _runtime.IsRegistered;
        AslStatusText = _runtime.IsRegistered
            ? _runtime.RegisteredSince is { } since
                ? $"ASL Registered · {DurationText.Format(DateTimeOffset.UtcNow - since)}"
                : "ASL Registered"
            : _runtime.RegistrationStatus;
        PrivateNodes.RefreshRptConfHelp();
    }

    private void ApplyReconnect(ReconnectStatus status)
    {
        IsReconnecting = status.Active;
        RefreshLinks();
    }

    private bool IsFavoriteNode(string node) => FavoriteNodes.Any(f => f.Node == node);

    /// <summary>Star on a linked-node card. A new favourite is named after what the node reported about itself.</summary>
    private async void ToggleFavoriteNode(string node)
    {
        bool want = !IsFavoriteNode(node);
        string? label = null;
        if (want && _runtime.Connections.FirstOrDefault(c => c.Node == node)?.Info is { } info)
        {
            label = info.Description.Trim();
            if (label.Length == 0) label = info.Callsign.Trim();
        }
        if (await UpdateFavoriteAsync(node, want, label))
            LogActivity(want ? $"Node {node} added to favorites." : $"Node {node} removed from favorites.");
    }

    /// <summary>Rename box on a linked-node card; an empty name keeps the saved one.</summary>
    private async void SaveFavoriteNodeLabel(string node, string label)
    {
        if (await UpdateFavoriteAsync(node, favorite: true, label))
            LogActivity($"Saved favorite {node}{(label.Trim().Length > 0 ? $" as \"{label.Trim()}\"" : "")}.");
    }

    private string LabelFor(string node) =>
        _runtime.Config.Settings.FavoriteLabels.TryGetValue(node, out var label) ? label : "";

    /// <summary>"[node] " so log lines identify the link clearly.</summary>
    private string Tag(string node) => _runtime.Connections.Count > 1 ? $"[{node}] " : "";

    /// <summary>
    /// Brings the link rows, the hero card and the PTT state in line with the runtime's connections.
    /// Runs on the UI thread whenever <see cref="NodeRuntime.ConnectionsChanged"/> fires.
    /// </summary>
    private void RefreshLinks()
    {
        var conns = _runtime.Connections;

        for (int i = LinkItems.Count - 1; i >= 0; i--)
        {
            string node = LinkItems[i].Node;
            if (!conns.Any(c => c.Node == node)) LinkItems.RemoveAt(i);
        }

        foreach (var c in conns)
        {
            var item = LinkItems.FirstOrDefault(l => l.Node == c.Node);
            if (item == null)
            {
                item = new LinkItemViewModel(c.Node, LabelFor, SelectTransmitNode, ToggleMuteNode, DisconnectOne,
                    IsFavoriteNode, ToggleFavoriteNode, SaveFavoriteNodeLabel,
                    IsAutoConnectTarget, ToggleAutoConnectNode,
                    onEditingEnded: () => ReorderLinkItems(_runtime.Connections));
                LinkItems.Add(item);
            }
            item.Refresh(c);
        }

        ReorderLinkItems(conns);

        if (!HasMultipleLinks) IsConfirmingDisconnectAll = false;
        OnPropertyChanged(nameof(HasLinks));
        OnPropertyChanged(nameof(HasMultipleLinks));
        OnPropertyChanged(nameof(LinkCountText));
        OnPropertyChanged(nameof(DisconnectAllText));
        OnPropertyChanged(nameof(CanConnect));
        OnPropertyChanged(nameof(CanDisconnect));
        OnPropertyChanged(nameof(IsConnected));

        IsRemoteKeyed = LinkItems.Any(l => l.IsReceiving);
        IsTransmitting = _runtime.Links.Any(l => l.Ptt.IsPttActive);
        RefreshTransmit();
        RefreshHero(conns);
    }

    private void OnRuntimeLinkActivityChanged(string node) => OnUi(() => SyncActivityAndReorder(node));

    private void SyncActivityAndReorder(string node)
    {
        var conn = _runtime.Connections.FirstOrDefault(c => c.Node == node);
        var item = LinkItems.FirstOrDefault(l => l.Node == node);
        if (conn == null || item == null) return;
        item.NoteActivity(conn.LastActivitySeq);
        ReorderLinkItems(_runtime.Connections);
    }

    private void ReorderLinkItems(IReadOnlyList<NodeConnection> conns)
    {
        if (!_isForeground)
        {
            _needsLinkReorder = true;
            return;
        }
        if (LinkItems.Count <= 1 || LinkItems.Any(l => l.IsEditingLabel)) return;

        var connectOrder = new Dictionary<string, int>(conns.Count, StringComparer.Ordinal);
        for (int i = 0; i < conns.Count; i++)
            connectOrder[conns[i].Node] = i;

        var entries = new LinkActivityOrder.Entry[LinkItems.Count];
        for (int i = 0; i < LinkItems.Count; i++)
        {
            var item = LinkItems[i];
            int idx = connectOrder.TryGetValue(item.Node, out int found) ? found : int.MaxValue;
            entries[i] = new LinkActivityOrder.Entry(item.Node, idx, item.LastActivitySeq);
        }

        var ordered = LinkActivityOrder.Order(entries, SortLinksByActivity);
        for (int i = 0; i < ordered.Count; i++)
        {
            string targetNode = ordered[i];
            if (LinkItems[i].Node == targetNode) continue;
            for (int j = i + 1; j < LinkItems.Count; j++)
            {
                if (LinkItems[j].Node == targetNode)
                {
                    var moved = LinkItems[j];
                    LinkItems.RemoveAt(j);
                    LinkItems.Insert(i, moved);
                    break;
                }
            }
        }
    }

    /// <summary>Reconnect status with a live countdown ("in 42 s") while a retry is waiting.</summary>
    private static string ReconnectText(NodeConnection c)
    {
        var r = c.Reconnect;
        if (r.RetryAt is not { } at) return r.Message;
        double left = (at - DateTimeOffset.UtcNow).TotalSeconds;
        return left > 0
            ? $"Reconnecting to node {c.Node} in {Math.Ceiling(left):0} s (attempt {r.Attempt})."
            : $"Reconnecting to node {c.Node} (attempt {r.Attempt})…";
    }

    /// <summary>The hero card shows the transmit node (the one you are talking to) and a hint about the others.</summary>
    private void RefreshHero(IReadOnlyList<NodeConnection> conns)
    {
        if (conns.Count == 0)
        {
            ConnectionStateBadgeText = "DISCONNECTED";
            ConnectedNodeDisplay = "Not Connected";
            ConnectedNodeDetails = "Enter a node number to connect";
            LatencyText = "-- ms";
            return;
        }

        string? txNode = _runtime.TransmitNode;
        var tx = conns.FirstOrDefault(c => c.Node == txNode);
        if (tx == null)
        {
            ConnectionStateBadgeText = $"{conns.Count} LINKED";
            ConnectedNodeDisplay = "No transmit node";
            ConnectedNodeDetails = "Tap “Transmit here” on a linked node to choose where your voice goes.";
            LatencyText = "-- ms";
            return;
        }

        var item = LinkItems.First(l => l.Node == tx.Node);
        ConnectionStateBadgeText = item.StatusText;
        ConnectedNodeDisplay = $"Node {tx.Node}";

        string details = tx.Reconnect.Active && !item.IsConnected ? ReconnectText(tx)
            : tx.Info == null ? "Resolving…"
            : tx.IsPrivate
                ? (string.IsNullOrWhiteSpace(tx.PrivateName) ? "Private node" : $"{tx.PrivateName} · Private")
            : string.IsNullOrWhiteSpace(tx.Info.Callsign)
                ? $"{tx.Info.Description} ({tx.Info.EndPoint.Address})"
                : $"{tx.Info.Callsign} • {tx.Info.Description} ({tx.Info.EndPoint.Address})";
        if (conns.Count > 1)
            details += $" · also listening: {string.Join(", ", conns.Where(c => c != tx).Select(c => c.Node))}";
        ConnectedNodeDetails = details;
    }

    private void AttachLink(NodeLink link)
    {
        if (_watches.ContainsKey(link)) return;

        string node = link.Target.NodeNumber;
        bool first = _watches.Count == 0;
        var watch = new LinkWatch { Node = node };
        if (_keySenders.Contains(node)) watch.KeyedAtTicks = RxActivity.KnownKeySender;

        // Some nodes send audio without a KEY control frame, so voice frames with sound in them also count as
        // "receiving" for those nodes. Silent frames (a hub streaming idle audio) only keep a KEY alive.
        void OnVoice(ushort _, ReadOnlyMemory<byte> payload)
        {
            long now = Environment.TickCount64;
            System.Threading.Interlocked.Exchange(ref watch.LastVoiceTicks, now);
            double level = RxActivity.RmsDbfs(payload.Span);
            if (level > RxActivity.SoundRmsDbfs)
            {
                watch.LastSoundDbfs = level;
                System.Threading.Interlocked.Exchange(ref watch.LastSoundTicks, now);
            }
        }

        void OnState(Iax2SessionState s) => OnUi(() =>
        {
            LogActivity($"{Tag(node)}IAX2 Session State: {LinkItemViewModel.StateText(s)}");
            RefreshLinks();
        });

        void OnKeyed(bool keyed)
        {
            if (!keyed) System.Threading.Interlocked.Exchange(ref watch.LastSoundTicks, 0);
            OnUi(() =>
            {
                var item = LinkItems.FirstOrDefault(l => l.Node == node);
                watch.Keyed = keyed;
                if (keyed) { watch.KeyedAtTicks = Environment.TickCount64; _keySenders.Add(node); }
                if (item != null) { item.IsReceiving = IsHeard(watch); item.NoteHeard(); }
                IsRemoteKeyed = LinkItems.Any(l => l.IsReceiving);
                LogActivity(_runtime.Connections.Count > 1
                    ? keyed ? $"<<< Node {node} keyed (RX active)" : $"<<< Node {node} unkeyed"
                    : keyed ? "<<< Remote Node Keyed (RX Active)" : "<<< Remote Node Unkeyed");
            });
        }

        void OnMessage(string msg)
        {
            var parsed = AslTextParser.Parse(msg);
            if (parsed.Kind == AslTextMessageKind.Handshake) return;
            if (parsed.Kind == AslTextMessageKind.LinkList)
            {
                string summary = AslTextParser.FormatLinkedNodes(parsed.LinkedNodes, link.Session.LocalNodeNumber, maxShown: 8);
                OnUi(RefreshLinks);
                if (summary == watch.LastLinkSummary) return;
                watch.LastLinkSummary = summary;
                if (summary.Length > 0)
                    LogActivity($"[LINKS] {Tag(node)}Node {node} linked to: {summary}");
                return;
            }
            if (parsed.Kind == AslTextMessageKind.Status)
            {
                string summary = AslTextParser.FormatLinkedNodes(parsed.LinkedNodes, link.Session.LocalNodeNumber, maxShown: 8);
                watch.LastLinkSummary = summary;
                OnUi(RefreshLinks);
                string keyedState = parsed.IsKeyed == true ? "keyed" : "idle";
                LogActivity(summary.Length > 0
                    ? $"[STATUS] {Tag(node)}Node {parsed.SourceNode ?? node} ({keyedState}), linked to: {summary}"
                    : $"[STATUS] {Tag(node)}Node {parsed.SourceNode ?? node} ({keyedState}), no other links.");
                return;
            }
            LogActivity($"[NODE MSG] {Tag(node)}{msg}");
        }
        void OnPtt(bool active, PttSource source) => OnUi(() => OnPttStateChanged(node, active, source));
        void OnWarning(string msg) => LogActivity($"[PTT WARNING] {Tag(node)}{msg}");
        void OnInput(AudioLevels l) { if (ReferenceEquals(TxLink, link)) _micMeter = ToMeter(l); }
        void OnOutput(AudioLevels l) => watch.RxLevel = ToMeter(l);

        link.Session.StateChanged += OnState;
        link.Session.RemoteKeyedChanged += OnKeyed;
        link.Session.VoiceFrameReceived += OnVoice;
        link.Session.NodeMessageReceived += OnMessage;
        link.Ptt.PttStateChanged += OnPtt;
        link.Ptt.TimeOutTimerExceeded += OnTimeOutExceeded;
        link.Ptt.WarningLogged += OnWarning;
        link.Audio.InputLevelChanged += OnInput;
        link.Audio.OutputLevelChanged += OnOutput;

        watch.Detach = () =>
        {
            link.Session.StateChanged -= OnState;
            link.Session.RemoteKeyedChanged -= OnKeyed;
            link.Session.VoiceFrameReceived -= OnVoice;
            link.Session.NodeMessageReceived -= OnMessage;
            link.Ptt.PttStateChanged -= OnPtt;
            link.Ptt.TimeOutTimerExceeded -= OnTimeOutExceeded;
            link.Ptt.WarningLogged -= OnWarning;
            link.Audio.InputLevelChanged -= OnInput;
            link.Audio.OutputLevelChanged -= OnOutput;
        };
        _watches[link] = watch;

        if (first)
        {
            // The first link adopts the mode it was created with (from Settings, or what the user last chose).
            TotCounterText = FormatTot(TimeSpan.Zero, link.Ptt.TimeOutTimerLimit);
            IsToggleMode = link.Ptt.Mode == PttMode.Toggle;
            PttModeLabel = IsToggleMode ? "Toggle (Click)" : "Momentary (Hold)";
        }
        else
        {
            link.Ptt.Mode = IsToggleMode ? PttMode.Toggle : PttMode.Momentary;
        }

        RefreshLinks();
    }

    private void DetachLink(NodeLink link)
    {
        if (_watches.Remove(link, out var watch)) watch.Detach();

        if (_watches.Count == 0)
        {
            _idReminder.Reset();
            IsTransmitting = false;
            IsRemoteKeyed = false;
            TxDurationDisplay = "00:00";
            TotProgressPercent = 0;
            TotCounterText = FormatTot(TimeSpan.Zero, TotLimit);
            _micMeter = 0;
        }

        RefreshLinks();
    }

    // --- Link event handlers (marshalled to the UI thread by the callers) ---

    private void OnPttStateChanged(string node, bool active, PttSource source)
    {
        IsTransmitting = _runtime.Links.Any(l => l.Ptt.IsPttActive);
        AppServices.HapticFeedback?.Invoke(active);
        string where = _runtime.Connections.Count > 1 ? $" to node {node}" : "";
        if (active)
        {
            _idReminder.TransmissionStarted();
            LogActivity($">>> Local PTT Keyed via {source}{where}");
        }
        else
        {
            LogActivity(">>> Local PTT Unkeyed");
            if (IsTransmitting) return;   // another link is still keyed (cannot normally happen)
            TxDurationDisplay = "00:00";
            TotCounterText = FormatTot(TimeSpan.Zero, TotLimit);
            TotProgressPercent = 0;
        }
    }

    private void OnTimeOutExceeded() =>
        LogActivity("[TOT EXCEEDED] Push-To-Talk auto-unkeyed to prevent transmitter lockup.");

    /// <summary>Maps RMS level -60..0 dBFS onto 0..1 so ordinary speech moves the bar sensibly.</summary>
    private static float ToMeter(AudioLevels l) => (float)Math.Clamp((l.RmsDbfs + 60.0) / 60.0, 0.0, 1.0);

    private int _tick;

    private static bool IsHeard(LinkWatch w) =>
        RxActivity.IsHeard(w.Keyed, w.KeyedAtTicks, System.Threading.Interlocked.Read(ref w.LastVoiceTicks),
            System.Threading.Interlocked.Read(ref w.LastSoundTicks), Environment.TickCount64);

    private void OnUiTimerTick()
    {
        var link = TxLink;

        if (IsTransmitting && link != null)
        {
            var duration = link.Ptt.CurrentTxDuration;
            TxDurationDisplay = $"{duration.Minutes:D2}:{duration.Seconds:D2}";
            TotCounterText = FormatTot(duration, link.Ptt.TimeOutTimerLimit);
            TotProgressPercent = Math.Clamp(duration.TotalSeconds / link.Ptt.TimeOutTimerLimit.TotalSeconds, 0.0, 1.0);
        }

        MicAudioLevel = _micMeter;

        // Per-node RX highlight: keyed by control frame OR voice frames within RxActivity.VoiceHold.
        bool anyRx = false;
        foreach (var w in _watches.Values)
        {
            var li = LinkItems.FirstOrDefault(l => l.Node == w.Node);
            if (li == null || !li.IsConnected) continue;
            bool on = IsHeard(w);
            if (li.IsReceiving != on)
            {
                li.IsReceiving = on;
                li.NoteHeard();
                // Diagnostic for "false RX" reports: a node lit by voice frames alone (no KEY) is logged once per
                // transmission with the frame level, so a log shows which node it was, when, and how loud. Info level:
                // false-RX logs arrive from users who never turned on Detailed logging.
                if (on && !w.Keyed && w.KeyedAtTicks == 0 && !w.LoggedVoiceOnly)
                {
                    w.LoggedVoiceOnly = true;
                    NodeX.Core.Diagnostics.DiagnosticLog.Default.Info("rx",
                        $"node {w.Node}: receiving by voice frames without KEY (level {w.LastSoundDbfs:F0} dBFS)");
                }
                if (!on) w.LoggedVoiceOnly = false;
            }
            anyRx |= on;
        }
        if (IsRemoteKeyed != anyRx) IsRemoteKeyed = anyRx;

        // The speaker meter shows the loudest linked node.
        float rx = 0;
        foreach (var w in _watches.Values) rx = Math.Max(rx, w.RxLevel);
        RxAudioLevel = rx;

        if (IsConnected && link != null)
        {
            LatencyText = link.Session.RoundTripTime > TimeSpan.Zero
                ? $"{link.Session.RoundTripTime.TotalMilliseconds:F0} ms"
                : "-- ms";
        }

        // Once a second is plenty for round-trip times and the "registered for ..." badge. A badge that shows
        // registered is re-checked too, so it turns from green to "lapsed" when refreshes have stopped (the phone
        // slept) instead of staying green while far nodes no longer know this node.
        if (_tick % 10 == 0 && (_runtime.IsRegistered || IsAslRegistered || _runtime.RegistrationLapsed))
        {
            _runtime.RenewIfLapsed();
            ApplyRegistration();
        }
        if (_tick % 10 == 0 && IsReconnecting) RefreshHero(_runtime.Connections);
        if (++_tick % 10 == 0 && LinkItems.Count > 0)
        {
            foreach (var c in _runtime.Connections)
                LinkItems.FirstOrDefault(l => l.Node == c.Node)?.RefreshRtt(c);
        }
    }

    // --- helpers ---

    private void OnUi(Action action)
    {
        if (_disposed) return;
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(() => { if (!_disposed) action(); });
    }

    /// <summary>
    /// Makes remote text safe to log and copy. Asterisk text frames end with a NUL, and the Windows clipboard
    /// ends text at the first NUL, so Copy silently dropped everything logged after such a message. Other control
    /// characters (including line breaks, which would split one entry across lines) become spaces.
    /// </summary>
    public static string SanitizeLogText(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";

        var sb = new System.Text.StringBuilder(text.Length);
        foreach (char ch in text)
        {
            if (ch == '\0') continue;
            sb.Append(char.IsControl(ch) ? ' ' : ch);
        }
        return sb.ToString().Trim();
    }

    private void LogActivity(string text)
    {
        string clean = SanitizeLogText(text);
        string entry = $"[{DateTime.Now:HH:mm:ss}] {clean}";
        NodeX.Core.Diagnostics.DiagnosticLog.Default.Info("event", clean);   // same line, with millisecond time, in the log file

        OnUi(() =>
        {
            ActivityLog.Insert(0, entry);
            while (ActivityLog.Count > 100) ActivityLog.RemoveAt(ActivityLog.Count - 1);
        });
    }
}
