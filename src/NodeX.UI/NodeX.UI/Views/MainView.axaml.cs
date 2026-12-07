using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using NodeX.UI.ViewModels;

namespace NodeX.UI.Views;

public partial class MainView : UserControl
{
    /// <summary>Widths below this use the single-column phone layout with the PTT button docked at the bottom.</summary>
    public const double NarrowBreakpoint = 720;

    /// <summary>The one-row header (brand, station, badges, settings) needs more room than the body does.</summary>
    public const double CompactHeaderBreakpoint = 1000;

    /// <summary>
    /// Heights below this (a phone turned sideways, a split-screen window) keep the PTT bar docked at the bottom
    /// even when the width is large enough for two columns, so the key is never scrolled out of reach.
    /// </summary>
    public const double ShortHeightBreakpoint = 520;

    private enum HeaderMode { Wide, Compact, Short, Spacious }

    private bool? _narrow;
    private bool? _short;

    /// <summary>Phone bottom-navigation tabs. On wide layouts everything is on one page and this is ignored.</summary>
    private enum Tab { Radio, Nodes, Keypad, Log }
    private Tab _tab = Tab.Radio;
    private HeaderMode? _headerMode;

    public MainView()
    {
        InitializeComponent();
        AppServices.TabBackHandler = GoBackTab;

        var pttButton = this.FindControl<Button>("PttButton");
        if (pttButton != null)
        {
            pttButton.AddHandler(InputElement.PointerPressedEvent, OnPttPointerPressed, RoutingStrategies.Tunnel);
            pttButton.AddHandler(InputElement.PointerReleasedEvent, OnPttPointerReleased, RoutingStrategies.Tunnel);
            pttButton.AddHandler(InputElement.PointerCaptureLostEvent, OnPttPointerReleased, RoutingStrategies.Tunnel);
        }

        FavoritesList.AddHandler(InputElement.PointerPressedEvent, OnFavPointerPressed, RoutingStrategies.Tunnel);
        FavoritesList.AddHandler(InputElement.PointerMovedEvent, OnFavPointerMoved, RoutingStrategies.Tunnel);
        FavoritesList.AddHandler(InputElement.PointerReleasedEvent, OnFavPointerReleased, RoutingStrategies.Tunnel);
        FavoritesList.AddHandler(InputElement.PointerCaptureLostEvent, OnFavCaptureLost, RoutingStrategies.Tunnel);

        AddHandler(InputElement.KeyDownEvent, OnViewKeyDown, RoutingStrategies.Bubble);
        AddHandler(InputElement.KeyUpEvent, OnViewKeyUp, RoutingStrategies.Bubble);

        SizeChanged += (_, e) =>
        {
            RefreshResponsiveLayout(e.NewSize);
        };
        PropertyChanged += (_, e) =>
        {
            if (e.Property == FontSizeProperty) RefreshResponsiveLayout(Bounds.Size);
        };
    }

    private void RefreshResponsiveLayout(Size size)
    {
        bool isShort = size.Height < ShortHeightBreakpoint;
        double scale = Math.Max(1, FontSize / 14);
        ApplyHeaderLayout(size.Width < CompactHeaderBreakpoint * scale
            ? isShort ? HeaderMode.Short
              : (scale > 1.1 || size.Width < NarrowBreakpoint) ? HeaderMode.Spacious
              : HeaderMode.Compact
            : HeaderMode.Wide);
        ApplyLayout(size.Width < NarrowBreakpoint, isShort);
        ApplyPttSizing(size.Width < NarrowBreakpoint || isShort, isShort);
    }

    private void OnRemoveFavoriteClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: FavoriteItem item } && DataContext is MainViewModel vm)
            _ = vm.RemoveFavoriteAsync(item.Node);
    }

    private void OnToggleFavoriteAutoConnectClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: FavoriteItem item } && DataContext is MainViewModel vm)
            _ = vm.ToggleAutoConnectAsync(item.Node);
    }

    /// <summary>Opens the favourite's stats.allstarlink.org bubble chart in the system browser.</summary>
    private async void OnFavoriteBubbleChartClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: FavoriteItem { BubbleChartUri: { } uri } }) return;
        try
        {
            var launcher = TopLevel.GetTopLevel(this)?.Launcher;
            if (launcher != null) await launcher.LaunchUriAsync(uri);
        }
        catch (Exception)
        {
            // No browser available: nothing useful to show from a context menu.
        }
    }

    private void OnEditPrivateFavoriteClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: PrivateFavoriteItem item } && DataContext is MainViewModel vm)
            vm.EditPrivateFavorite(item.Entry);
    }

    private void OnRemovePrivateFavoriteClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: PrivateFavoriteItem item } && DataContext is MainViewModel vm)
            _ = vm.RemovePrivateFavoriteAsync(item.Entry);
    }

    private void OnTogglePrivateFavoriteAutoConnectClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: PrivateFavoriteItem item } && DataContext is MainViewModel vm)
            _ = vm.ToggleAutoConnectAsync(item.CanonicalTarget);
    }

    // --- Drag favourites to reorder. A plain click still connects (the Button gets it); once the pointer moves
    //     past a small threshold the drag takes over the pointer, so no click fires on release. ---

    private const double FavDragThreshold = 8;
    private int _favDragIndex = -1;
    private Point _favDragStart;
    private bool _favDragging;

    /// <summary>Index of the favourite chip under <paramref name="p"/> (relative to the list), or -1.</summary>
    private int FavIndexAt(Point p)
    {
        for (int i = 0; i < FavoritesList.ItemCount; i++)
        {
            var c = FavoritesList.ContainerFromIndex(i);
            if (c == null) continue;
            var origin = c.TranslatePoint(new Point(0, 0), FavoritesList);
            if (origin == null) continue;
            if (new Rect(origin.Value, c.Bounds.Size).Contains(p)) return i;
        }
        return -1;
    }

    private void SetFavDragVisual(int index)
    {
        for (int i = 0; i < FavoritesList.ItemCount; i++)
            if (FavoritesList.ContainerFromIndex(i) is { } c) c.Opacity = i == index ? 0.45 : 1;
    }

    private void OnFavPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(FavoritesList).Properties.IsLeftButtonPressed) return;
        _favDragStart = e.GetPosition(FavoritesList);
        _favDragIndex = FavIndexAt(_favDragStart);
        _favDragging = false;
    }

    private void OnFavPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_favDragIndex < 0 || DataContext is not MainViewModel vm) return;
        if (!e.GetCurrentPoint(FavoritesList).Properties.IsLeftButtonPressed) { EndFavDrag(save: false); return; }

        var pos = e.GetPosition(FavoritesList);
        if (!_favDragging)
        {
            if (Math.Abs(pos.X - _favDragStart.X) < FavDragThreshold && Math.Abs(pos.Y - _favDragStart.Y) < FavDragThreshold)
                return;
            _favDragging = true;
            e.Pointer.Capture(FavoritesList);   // takes the pointer from the chip's Button: no click on release
            SetFavDragVisual(_favDragIndex);
        }

        int over = FavIndexAt(pos);
        if (over >= 0 && over != _favDragIndex)
        {
            vm.MoveFavorite(_favDragIndex, over);
            _favDragIndex = over;
            // The containers are re-laid out after a move: dim the dragged chip once they are.
            Avalonia.Threading.Dispatcher.UIThread.Post(() => SetFavDragVisual(_favDragIndex),
                Avalonia.Threading.DispatcherPriority.Loaded);
        }
        e.Handled = true;
    }

    private void OnFavPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_favDragging) { e.Pointer.Capture(null); e.Handled = true; }
        EndFavDrag(save: true);
    }

    private void OnFavCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        // Our own Capture() call makes the Button lose the pointer; only a loss while dragging elsewhere ends it.
        if (_favDragging && e.Source == FavoritesList) EndFavDrag(save: true);
    }

    private void EndFavDrag(bool save)
    {
        bool wasDragging = _favDragging;
        _favDragIndex = -1;
        _favDragging = false;
        SetFavDragVisual(-1);
        if (wasDragging && save && DataContext is MainViewModel vm)
            _ = vm.SaveFavoriteOrderAsync();
    }

    /// <summary>Copies the whole event log (oldest line first) to the system clipboard.</summary>
    private async void OnCopyLogClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null) return;

        try
        {
            await clipboard.SetTextAsync(vm.GetLogText());
            vm.NoteLogCopied();
        }
        catch (Exception)
        {
            // Clipboard can be unavailable (locked by another app); nothing useful to show.
        }
    }

    private bool _spacePttDown;
    private WindowBase? _window;
    private bool _resumeRefreshPending;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as WindowBase;
        if (_window != null) _window.Deactivated += OnWindowDeactivated;
        AppServices.ViewResumeRefreshRequested += OnViewResumeRefreshRequested;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        AppServices.ViewResumeRefreshRequested -= OnViewResumeRefreshRequested;
        _resumeRefreshPending = false;
        if (_window != null) _window.Deactivated -= OnWindowDeactivated;
        _window = null;
        ReleaseSpacePtt();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnViewResumeRefreshRequested()
    {
        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
            ScheduleResumeRefresh();
        else
            Avalonia.Threading.Dispatcher.UIThread.Post(ScheduleResumeRefresh, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void ScheduleResumeRefresh()
    {
        if (TopLevel.GetTopLevel(this) == null) return;
        RefreshLayoutAfterResume();
        if (_resumeRefreshPending) return;
        _resumeRefreshPending = true;
        // On Android, Activated/OnResume can run one frame before SurfaceCreated finishes attaching the new Skia
        // surface; running a second pass inside RequestAnimationFrame guarantees the live surface repaints cleanly.
        TopLevel.GetTopLevel(this)?.RequestAnimationFrame(_ =>
        {
            _resumeRefreshPending = false;
            if (TopLevel.GetTopLevel(this) != null)
                RefreshLayoutAfterResume();
        });
    }

    /// <summary>
    /// Re-applies responsive layout and invalidates measure, arrange and visuals across the entire visual subtree so
    /// stale Android surface/text-layout caches never survive a background → foreground transition.
    /// </summary>
    public void RefreshLayoutAfterResume()
    {
        if (Bounds.Width > 0 && Bounds.Height > 0)
            RefreshResponsiveLayout(Bounds.Size);

        InvalidateSubtree(this);
        if (TopLevel.GetTopLevel(this) is { } topLevel)
        {
            topLevel.InvalidateMeasure();
            topLevel.InvalidateArrange();
            topLevel.InvalidateVisual();
        }
    }

    private static void InvalidateSubtree(Visual root)
    {
        if (root is Layoutable rootLayout)
        {
            rootLayout.InvalidateMeasure();
            rootLayout.InvalidateArrange();
        }
        root.InvalidateVisual();

        foreach (var visual in root.GetVisualDescendants())
        {
            if (visual is Layoutable layout)
            {
                layout.InvalidateMeasure();
                layout.InvalidateArrange();
            }
            visual.InvalidateVisual();
        }
    }

    /// <summary>
    /// Alt+Tab (or any switch away) while Space is held: the key-up goes to the other window, so release here.
    /// Otherwise the transmitter stayed keyed until the time-out timer (2026-11-21 review).
    /// </summary>
    private void OnWindowDeactivated(object? sender, EventArgs e) => ReleaseSpacePtt();

    /// <summary>Keys that keep their normal job and can never be the push-to-talk key.</summary>
    private static bool IsProtectedDesktopKey(Key key) => key is
        Key.None or Key.Space or Key.Escape or Key.Tab or Key.Enter or Key.Back or Key.Delete
        or Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LWin or Key.RWin or Key.CapsLock or Key.NumLock or Key.Scroll
        or Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.PageUp or Key.PageDown;

    /// <summary>
    /// Offers a key event to the chosen push-to-talk key (desktop). Press: only while no panel is in front and the
    /// focus is not in a text box, except while choosing the key. Release: always, so a key never stays "held".
    /// Returns true when the event was used.
    /// </summary>
    private bool OfferDesktopPttKey(KeyEventArgs e, bool down)
    {
        if (!AppServices.DesktopKeyPtt || IsProtectedDesktopKey(e.Key) || e.KeyModifiers != KeyModifiers.None && down) return false;
        var mapper = AppServices.HardwarePtt;
        if (down && !mapper.IsLearning)
        {
            if (e.Source is TextBox) return false;
            if (DataContext is MainViewModel vm
                && (vm.IsSettingsOpen || vm.IsSearchOpen || vm.IsPrivateNodesOpen || vm.IsHistoryOpen || vm.IsCastOpen || !vm.CanKey))
                return false;
        }
        return mapper.OnKey(NodeX.Core.HardwarePttMapper.DesktopKeyBase + (int)e.Key, down, isRepeat: false);
    }

    private void ReleaseSpacePtt()
    {
        AppServices.HardwarePtt.ReleaseHeld();
        if (!_spacePttDown) return;
        _spacePttDown = false;
        if (DataContext is MainViewModel vm) _ = vm.HandleSpacebarPttAsync(false);
    }

    private void OnViewKeyDown(object? sender, KeyEventArgs e)
    {
        if (OfferDesktopPttKey(e, true)) { e.Handled = true; return; }
        // Space belongs to the focused control when it has a use for it (typing, pressing, opening a list).
        if (e.Key != Key.Space || e.Source is TextBox or Button or ComboBox or ComboBoxItem or ListBoxItem or Slider) return;
        if (_spacePttDown) { e.Handled = true; return; }
        if (DataContext is MainViewModel vm)
        {
            if (vm.IsSettingsOpen || vm.IsSearchOpen || vm.IsPrivateNodesOpen || vm.IsHistoryOpen || vm.IsCastOpen) return;   // a panel is in front
            _spacePttDown = true;
            e.Handled = true;
            _ = vm.HandleSpacebarPttAsync(true);
        }
    }

    private void OnViewKeyUp(object? sender, KeyEventArgs e)
    {
        if (OfferDesktopPttKey(e, false)) { e.Handled = true; return; }
        if (e.Key != Key.Space || !_spacePttDown) return;
        _spacePttDown = false;
        e.Handled = true;
        if (DataContext is MainViewModel vm)
            _ = vm.HandleSpacebarPttAsync(false);
    }

    private void OnPttPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainViewModel vm && !vm.IsToggleMode)
        {
            _ = vm.PttDownAsync();
        }
    }

    private void OnPttPointerReleased(object? sender, PointerEventArgs e)
    {
        if (DataContext is MainViewModel vm && !vm.IsToggleMode)
        {
            _ = vm.PttUpAsync();
        }
    }

    private void OnNavClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out int i) && i is >= 0 and <= 3)
            SelectTab((Tab)i);
    }

    private void OnGoToNodesClick(object? sender, RoutedEventArgs e) => SelectTab(Tab.Nodes);

    /// <summary>Tabs visited before the current one (most recent last), so Back returns to where you were.</summary>
    private readonly List<Tab> _tabHistory = [];

    /// <summary>
    /// Back on a phone tab other than Radio: return to the previous tab, or Radio when there is no history.
    /// False on the Radio tab (the platform then sends the app to the background) and on wide layouts.
    /// </summary>
    public bool GoBackTab()
    {
        if (_narrow != true || _tab == Tab.Radio) return false;

        var target = Tab.Radio;
        if (_tabHistory.Count > 0)
        {
            target = _tabHistory[^1];
            _tabHistory.RemoveAt(_tabHistory.Count - 1);
        }
        SelectTab(target, record: false);
        return true;
    }

    private void SelectTab(Tab tab, bool record = true)
    {
        if (_narrow != true)
        {
            // Wide layout: one page with everything on it. Highlight the tab and scroll its card into view
            // (also when it is already the selected tab, since the user may have scrolled away since).
            _tab = tab;
            UpdateNavSelection();
            switch (tab)
            {
                case Tab.Radio: BodyScroll.Offset = default; break;
                case Tab.Nodes: ConnectCard.BringIntoView(); break;
                case Tab.Keypad: DtmfCard.BringIntoView(); break;
                case Tab.Log: LogCard.BringIntoView(); break;
            }
            return;
        }

        if (_tab == tab) return;
        if (record)
        {
            _tabHistory.Remove(tab);   // no loops: a tab appears once, at its latest visit
            _tabHistory.Add(_tab);
            if (_tabHistory.Count > 8) _tabHistory.RemoveAt(0);
        }
        _tab = tab;
        if (_narrow == true)
        {
            ApplyBodyLayout(narrow: true, dock: true);
            BodyScroll.Offset = default;   // each tab starts at its top
        }
        UpdateNavSelection();
    }

    private void UpdateNavSelection()
    {
        NavRadio.Classes.Set("selected", _tab == Tab.Radio);
        NavNodes.Classes.Set("selected", _tab == Tab.Nodes);
        NavKeypad.Classes.Set("selected", _tab == Tab.Keypad);
        NavLog.Classes.Set("selected", _tab == Tab.Log);
    }

    // ------------------------------------------------------------------------------------------
    // Responsive layout. The same cards are re-parented between a wide two-column arrangement
    // (desktop/tablet landscape) and a single scrolling column with a docked PTT bar (phones), so
    // there is one set of controls and bindings for both.
    // ------------------------------------------------------------------------------------------

    private void ApplyLayout(bool narrow, bool isShort)
    {
        if (_narrow == narrow && _short == isShort) return;
        _narrow = narrow;
        _short = isShort;

        // The PTT bar docks whenever the screen is narrow OR short; the column count follows width only.
        var dock = narrow || isShort;

        Classes.Set("narrow", dock);   // finger-sized targets wherever the PTT bar is docked

        ApplyBodyLayout(narrow, dock);
        ApplyPttSizing(dock, isShort);

        // The bottom bar is always shown. On phones its tabs switch pages (and the links summary in the header is
        // replaced by the Radio tab's rows); on wide layouts everything is already on screen, so its tabs scroll to
        // the matching card instead.
        NavBar.IsVisible = true;
        HeaderLinksStrip.IsVisible = !narrow;
        if (!narrow) _tabHistory.Clear();
        UpdateNavSelection();
        ApplyConnectLayout(narrow);

    }

    private void ApplyHeaderLayout(HeaderMode mode)
    {
        if (_headerMode == mode) return;
        _headerMode = mode;

        if (mode == HeaderMode.Short)
        {
            // Short screens (phone in landscape): brand | station | settings on one row, badges on a thin second row.
            HeaderBorder.Padding = new Thickness(12, 8);
            HeaderGrid.ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,Auto");
            HeaderGrid.RowDefinitions = RowDefinitions.Parse("Auto,Auto");

            Place(BrandPanel, row: 0, column: 0, columnSpan: 1);
            Place(StationBadge, row: 0, column: 1, columnSpan: 1);
            Place(HeaderActions, row: 0, column: 2, columnSpan: 1);
            Place(BadgesPanel, row: 1, column: 0, columnSpan: 3);

            StationBadge.Padding = new Thickness(12, 5);
            StationBadge.CornerRadius = new CornerRadius(16);
            StationBadge.HorizontalAlignment = HorizontalAlignment.Center;
            StationBadge.Margin = new Thickness(8, 0, 8, 0);
            BadgesPanel.Margin = new Thickness(0, 6, 0, 0);
            HeaderActions.Margin = new Thickness(0);
            BrandTagline.IsVisible = false;
        }
        else if (mode == HeaderMode.Spacious)
        {
            HeaderBorder.Padding = new Thickness(12, 8);
            HeaderGrid.ColumnDefinitions = ColumnDefinitions.Parse("*,Auto");
            HeaderGrid.RowDefinitions = RowDefinitions.Parse("Auto,Auto,Auto");
            Place(BrandPanel, 0, 0, 1);
            Place(HeaderActions, 0, 1, 1);
            Place(StationBadge, 1, 0, 2);
            Place(BadgesPanel, 2, 0, 2);
            StationBadge.Padding = new Thickness(12, 5);
            StationBadge.CornerRadius = new CornerRadius(14);
            StationBadge.HorizontalAlignment = HorizontalAlignment.Stretch;
            StationBadge.Margin = new Thickness(0, 6, 0, 0);
            BadgesPanel.Margin = new Thickness(0, 6, 0, 0);
            HeaderActions.Margin = new Thickness(0);
            BrandTagline.IsVisible = false;
        }
        else if (mode == HeaderMode.Compact)
        {
            // Slim compact header: Row 0 has brand + station badge + actions; Row 1 has registration/BLE badges.
            HeaderBorder.Padding = new Thickness(12, 8);
            HeaderGrid.ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,Auto");
            HeaderGrid.RowDefinitions = RowDefinitions.Parse("Auto,Auto");

            Place(BrandPanel, row: 0, column: 0, columnSpan: 1);
            Place(StationBadge, row: 0, column: 1, columnSpan: 1);
            Place(HeaderActions, row: 0, column: 2, columnSpan: 1);
            Place(BadgesPanel, row: 1, column: 0, columnSpan: 3);

            StationBadge.Padding = new Thickness(14, 6);
            StationBadge.CornerRadius = new CornerRadius(20);
            StationBadge.HorizontalAlignment = HorizontalAlignment.Center;
            StationBadge.Margin = new Thickness(8, 0, 8, 0);
            BadgesPanel.Margin = new Thickness(0, 6, 0, 0);
            HeaderActions.Margin = new Thickness(0);
            BrandTagline.IsVisible = false;
        }
        else
        {
            HeaderBorder.Padding = new Thickness(16, 12);
            HeaderGrid.ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,Auto,Auto");
            HeaderGrid.RowDefinitions = RowDefinitions.Parse("Auto");

            Place(BrandPanel, row: 0, column: 0, columnSpan: 1);
            Place(StationBadge, row: 0, column: 1, columnSpan: 1);
            Place(BadgesPanel, row: 0, column: 2, columnSpan: 1);
            Place(HeaderActions, row: 0, column: 3, columnSpan: 1);

            StationBadge.Padding = new Thickness(14, 6);
            StationBadge.CornerRadius = new CornerRadius(20);
            StationBadge.HorizontalAlignment = HorizontalAlignment.Center;
            StationBadge.Margin = new Thickness(8, 0, 8, 0);
            BadgesPanel.Margin = new Thickness(0);
            HeaderActions.Margin = new Thickness(10, 0, 0, 0);
            BrandTagline.IsVisible = true;
        }

        HeaderGrid.InvalidateMeasure();
        StationBadge.InvalidateMeasure();
        StationDisplayTextBlock.InvalidateMeasure();
        BadgesPanel.InvalidateMeasure();
    }

    private void ApplyBodyLayout(bool narrow, bool dock)
    {
        // Take every card out of whatever currently holds it, then place it for the new layout.
        foreach (var card in new Control[] { HeroCard, LinksCard, PttCard, ConnectCard, DtmfCard, LogCard, IdReminderCard, CompactLinksCard })
        {
            Detach(card);
        }

        if (narrow)
        {
            BodyGrid.ColumnDefinitions = ColumnDefinitions.Parse("*");
            BodyScroll.Padding = new Thickness(12);
            LeftColumn.Margin = new Thickness(0);
            LeftColumn.Spacing = 12;
            RightColumn.IsVisible = false;
            Grid.SetColumn(RightColumn, 0);     // the grid has a single column now; a stale index crashes measure

            // One tab at a time. Radio: slim links (MIC/SPK meters, RX/TX gains, PTT and Speaker stay docked below).
            // Nodes: connect, favourites, full link rows. Keypad and Log are one card each.
            Control[] cards = _tab switch
            {
                Tab.Nodes => [ConnectCard, LinksCard],
                Tab.Keypad => [DtmfCard],
                Tab.Log => [LogCard],
                _ => [IdReminderCard, CompactLinksCard],
            };
            foreach (var card in cards)
            {
                LeftColumn.Children.Add(card);
            }

            LogCard.Height = double.NaN;
            ScrollViewer.SetVerticalScrollBarVisibility(LogTextBox, ScrollBarVisibility.Disabled);
        }
        else
        {
            BodyGrid.ColumnDefinitions = ColumnDefinitions.Parse("*,360");
            BodyScroll.Padding = new Thickness(16);
            LeftColumn.Margin = new Thickness(0, 0, 16, 0);
            LeftColumn.Spacing = 16;
            RightColumn.IsVisible = true;
            Grid.SetColumn(RightColumn, 1);

            // Two columns. PTT + MIC/SPK meters + RX/TX gains stay in the left column on tall screens; on short ones they dock below.
            foreach (var card in dock
                         ? new Control[] { HeroCard }
                         : new Control[] { HeroCard, PttCard })
            {
                LeftColumn.Children.Add(card);
            }
            foreach (var card in new Control[] { LinksCard, ConnectCard, DtmfCard, LogCard })
            {
                RightColumn.Children.Add(card);
            }

            LogCard.Height = 220;
            ScrollViewer.SetVerticalScrollBarVisibility(LogTextBox, ScrollBarVisibility.Auto);
        }

        // On phones only the Radio tab carries the docked PTT + meters frame.
        bool showDock = dock && (!narrow || _tab == Tab.Radio);
        PttDock.Child = showDock ? PttCard : null;
        PttDock.IsVisible = showDock;
    }

    private void ApplyPttSizing(bool narrow, bool isShort)
    {
        bool phone = _narrow == true;   // phone layout: the key shares a row with the speaker chip, extras are hidden
        double scale = Math.Max(1, FontSize / 14);
        MicMeterLabel.MinWidth = SpkMeterLabel.MinWidth = RxGainLabel.MinWidth = TxGainLabel.MinWidth = 32 * scale;
        MicMeterValue.MinWidth = SpkMeterValue.MinWidth = RxGainValue.MinWidth = TxGainValue.MinWidth = 36 * scale;

        if (isShort && !phone)
        {
            // Short landscape screen: put MIC/SPK meters on one compact row and RX/TX gains on one compact row.
            MetersGrid.ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,Auto,Auto,*,Auto");
            MetersGrid.RowDefinitions = RowDefinitions.Parse("Auto");
            MetersGrid.RowSpacing = 0;
            Place(MicMeterLabel, 0, 0, 1);
            Place(MicMeterBar, 0, 1, 1);
            Place(MicMeterValue, 0, 2, 1);
            Place(SpkMeterLabel, 0, 3, 1);
            Place(SpkMeterBar, 0, 4, 1);
            Place(SpkMeterValue, 0, 5, 1);
            SpkMeterLabel.Margin = new Thickness(14, 0, 0, 0);

            GainsGrid.ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,Auto,Auto,Auto,*,Auto,Auto");
            GainsGrid.RowDefinitions = RowDefinitions.Parse("Auto");
            GainsGrid.RowSpacing = 0;
            Place(RxGainLabel, 0, 0, 1);
            Place(RxGainSlider, 0, 1, 1);
            Place(RxGainValue, 0, 2, 1);
            Place(RxAutoLevelButton, 0, 3, 1);
            Place(TxGainLabel, 0, 4, 1);
            Place(TxGainSlider, 0, 5, 1);
            Place(TxGainValue, 0, 6, 1);
            Place(TxAutoLevelButton, 0, 7, 1);
            TxGainLabel.Margin = new Thickness(14, 0, 0, 0);
        }
        else
        {
            MetersGrid.ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,Auto");
            MetersGrid.RowDefinitions = RowDefinitions.Parse("Auto,Auto");
            MetersGrid.RowSpacing = narrow ? 4 : 10;
            Place(MicMeterLabel, 0, 0, 1);
            Place(MicMeterBar, 0, 1, 1);
            Place(MicMeterValue, 0, 2, 1);
            Place(SpkMeterLabel, 1, 0, 1);
            Place(SpkMeterBar, 1, 1, 1);
            Place(SpkMeterValue, 1, 2, 1);
            SpkMeterLabel.Margin = default;

            GainsGrid.ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,Auto,Auto");
            GainsGrid.RowDefinitions = RowDefinitions.Parse("Auto,Auto");
            GainsGrid.RowSpacing = narrow ? 4 : 6;
            Place(RxGainLabel, 0, 0, 1);
            Place(RxGainSlider, 0, 1, 1);
            Place(RxGainValue, 0, 2, 1);
            Place(RxAutoLevelButton, 0, 3, 1);
            Place(TxGainLabel, 1, 0, 1);
            Place(TxGainSlider, 1, 1, 1);
            Place(TxGainValue, 1, 2, 1);
            Place(TxAutoLevelButton, 1, 3, 1);
            TxGainLabel.Margin = default;
        }

        PttInner.HorizontalAlignment = HorizontalAlignment.Stretch;
        if (narrow)
        {
            PttRow.ColumnDefinitions = ColumnDefinitions.Parse("*,Auto");
            PttRow.HorizontalAlignment = HorizontalAlignment.Stretch;
            // A full-width bar the thumb can find without looking, slimmed vertically so RX/TX gains fit above it.
            PttDock.Padding = new Thickness(12, isShort ? 4 : 6);
            PttCard.Padding = isShort ? new Thickness(8, 6) : new Thickness(12, 8);
            PttCard.CornerRadius = new CornerRadius(12);
            PttInner.Spacing = isShort ? 4 : 6;
            PttButton.Width = double.NaN;
            PttButton.HorizontalAlignment = HorizontalAlignment.Stretch;
            PttButton.CornerRadius = PttFace.CornerRadius = new CornerRadius(14);
            PttButton.Height = Math.Max(isShort ? 56 : 68, (isShort ? 58 : 60) * scale);
            PttInfo.Width = double.NaN;
            PttInfo.HorizontalAlignment = HorizontalAlignment.Stretch;
            PttInfo.IsVisible = !isShort && !phone;   // phones: nothing but the meters, gains, key and chip (mode lives in Settings)
            PttCaption.IsVisible = false;
            PttModeHint.IsVisible = true;
        }
        else
        {
            PttRow.ColumnDefinitions = ColumnDefinitions.Parse("260,Auto");
            PttRow.HorizontalAlignment = HorizontalAlignment.Center;
            PttCard.Padding = new Thickness(20, 16);
            PttCard.CornerRadius = new CornerRadius(16);
            PttInner.Spacing = 12;
            PttButton.Width = 260;
            PttButton.HorizontalAlignment = HorizontalAlignment.Stretch;
            PttButton.CornerRadius = PttFace.CornerRadius = new CornerRadius(20);
            PttButton.Height = Math.Max(96, 86 * scale);
            PttInfo.Width = 300;
            PttInfo.HorizontalAlignment = HorizontalAlignment.Center;
            PttInfo.IsVisible = true;
            PttCaption.IsVisible = true;
            PttModeHint.IsVisible = true;
        }
    }

    private void ApplyConnectLayout(bool narrow)
    {
        // Same stacked layout at every width (the card is only ~360 px wide even on desktop, so one row
        // left the node box too cramped): star + node box on the first row, then two equal full-width buttons.
        ConnectGrid.ColumnDefinitions = ColumnDefinitions.Parse("Auto,*");
        ConnectGrid.RowDefinitions = RowDefinitions.Parse("Auto,Auto");
        Place(TargetFavButtons, row: 0, column: 0, columnSpan: 1);
        Place(TargetBox, row: 0, column: 1, columnSpan: 1);
        Place(ConnectButtons, row: 1, column: 0, columnSpan: 2);
        TargetFavButtons.Margin = new Thickness(0, 0, 8, 8);
        TargetBox.Margin = new Thickness(0, 0, 0, 8);
        ConnectButtons.ColumnDefinitions = ColumnDefinitions.Parse("*,*");
        ConnectButtons.HorizontalAlignment = HorizontalAlignment.Stretch;
    }

    private static void Place(Control control, int row, int column, int columnSpan)
    {
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column);
        Grid.SetColumnSpan(control, columnSpan);
    }

    private static void Detach(Control control)
    {
        switch (control.Parent)
        {
            case Panel panel:
                panel.Children.Remove(control);
                break;
            case Decorator decorator when ReferenceEquals(decorator.Child, control):
                decorator.Child = null;
                break;
            case ContentControl content when ReferenceEquals(content.Content, control):
                content.Content = null;
                break;
        }
    }
}
