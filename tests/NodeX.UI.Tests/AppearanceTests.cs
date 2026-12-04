using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NodeX.Core.Settings;
using NodeX.UI;
using NodeX.UI.ViewModels;
using NodeX.UI.Views;

namespace NodeX.Core.Tests;

public class AppearanceTests
{
    [AvaloniaTheory]
    [InlineData("Dark")]
    [InlineData("Light")]
    [InlineData("HighContrast")]
    [InlineData("Amoled")]
    [InlineData("Nord")]
    [InlineData("Terminal")]
    [InlineData("Sepia")]
    public void KeyedPtt_UsesTheThemeFillAndReadableText(string theme)
    {
        Appearance.Apply(Application.Current!, new() { Theme = theme, TextScale = 1.5 });
        using var vm = new MainViewModel { IsTransmitting = true };
        var view = new MainView { DataContext = vm };
        var window = new Window { Content = view, Width = 420, Height = 860 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
            var face = view.FindControl<Border>("PttFace")!;
            Assert.Contains("keyed", face.Classes);
            Assert.Equal(((ISolidColorBrush)Application.Current!.Resources["TransmitFillBrush"]!).Color,
                ((ISolidColorBrush)face.Background!).Color);
            var headline = face.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "PUSH TO TALK");
            Assert.Equal(((ISolidColorBrush)Application.Current.Resources["OnRedBrush"]!).Color,
                ((ISolidColorBrush)headline.Foreground!).Color);
            var output = Environment.GetEnvironmentVariable("NODEX_SCREENSHOT_DIR");
            if (!string.IsNullOrWhiteSpace(output))
            {
                Directory.CreateDirectory(output);
                using var bitmap = window.CaptureRenderedFrame();
                using var file = File.Create(Path.Combine(output, $"Keyed-{theme}.png"));
                bitmap!.Save(file, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("Dark")]
    [InlineData("Light")]
    [InlineData("HighContrast")]
    [InlineData("Amoled")]
    [InlineData("Nord")]
    [InlineData("Terminal")]
    [InlineData("Sepia")]
    public void TextAndTransmitColors_HaveReadableContrast(string theme)
    {
        Appearance.Apply(Application.Current!, new() { Theme = theme });
        Color ColorOf(string key) => ((ISolidColorBrush)Application.Current!.Resources[key]!).Color;
        double Luminance(Color c)
        {
            double Linear(byte channel) { double s = channel / 255d; return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
            return 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
        }
        double Ratio(string text, string background)
        {
            double a = Luminance(ColorOf(text)), b = Luminance(ColorOf(background));
            return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
        }
        Assert.True(Ratio("TextPrimaryBrush", "CardBackgroundBrush") >= 4.5, $"{theme}: TextPrimary on Card");
        Assert.True(Ratio("TextSecondaryBrush", "CardBackgroundBrush") >= 4.5, $"{theme}: TextSecondary on Card");
        Assert.True(Ratio("TextMutedBrush", "CardBackgroundBrush") >= 4.5, $"{theme}: TextMuted on Card");
        Assert.True(Ratio("TextMutedBrush", "HeaderBackgroundBrush") >= 4.5, $"{theme}: TextMuted on Header");
        Assert.True(Ratio("WarningTextBrush", "WarningBackgroundBrush") >= 4.5, $"{theme}: WarningText on WarningBackground");
        Assert.True(Ratio("OnRedBrush", "TransmitFillBrush") >= 4.5, $"{theme}: OnRed on TransmitFill");
        Assert.True(Ratio("OnGreenBrush", "RxGreenBrush") >= 4.5, $"{theme}: OnGreen on RxGreen");
    }

    [AvaloniaFact]
    public void SystemTheme_FollowsPlatformLightAndDark()
    {
        var app = Application.Current!;
        var settings = new NodeSettings { Theme = AppThemes.System };

        Appearance.Apply(app, settings, PlatformThemeVariant.Light);
        Assert.Equal(ThemeVariant.Light, app.RequestedThemeVariant);
        Assert.Equal(Color.Parse("#FFFFFF"), ((ISolidColorBrush)app.Resources["CardBackgroundBrush"]!).Color);

        Appearance.Apply(app, settings, PlatformThemeVariant.Dark);
        Assert.Equal(ThemeVariant.Dark, app.RequestedThemeVariant);
        Assert.Equal(Color.Parse("#161B22"), ((ISolidColorBrush)app.Resources["CardBackgroundBrush"]!).Color);

        Assert.Equal(AppThemes.Light, Appearance.ResolveEffectiveTheme(AppThemes.System, PlatformThemeVariant.Light));
        Assert.Equal(AppThemes.Dark, Appearance.ResolveEffectiveTheme(AppThemes.System, PlatformThemeVariant.Dark));
        Assert.Equal(AppThemes.Dark, Appearance.ResolveEffectiveTheme(AppThemes.System, null));
        Assert.Equal(AppThemes.Nord, Appearance.ResolveEffectiveTheme(AppThemes.Nord, PlatformThemeVariant.Light));
    }

    [AvaloniaFact]
    public void ThemeAndTextSize_UpdateExistingControls()
    {
        var view = new SettingsView();
        var window = new Window { Content = view, Width = 420, Height = 860 };
        window.Show();
        try
        {
            Appearance.Apply(Application.Current!, new() { Theme = "Light", TextScale = 1.5 });
            Dispatcher.UIThread.RunJobs();
            var title = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Station settings");
            Assert.Equal(33, title.FontSize);
            Assert.Equal(ThemeVariant.Light, Application.Current!.RequestedThemeVariant);
            Assert.Equal(21d, Application.Current.Resources["FontSize14"]);
            Assert.Equal(Color.Parse("#FFFFFF"), ((ISolidColorBrush)Application.Current.Resources["CardBackgroundBrush"]!).Color);
            Appearance.Apply(Application.Current, new() { Theme = "HighContrast" });
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(ThemeVariant.Dark, Application.Current.RequestedThemeVariant);
            Assert.Equal(Color.Parse("#FFFFFF"), ((ISolidColorBrush)Application.Current.Resources["CardBorderBrush"]!).Color);
            Assert.Equal(14d, Application.Current.Resources["FontSize14"]);
            Assert.Equal(22, title.FontSize);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("Dark", 1.0, 1050, 760, false)]
    [InlineData("Light", 1.5, 1050, 760, false)]
    [InlineData("HighContrast", 1.5, 420, 860, false)]
    [InlineData("Light", 1.5, 420, 860, true)]
    [InlineData("Dark", 1.0, 420, 860, true)]
    [InlineData("HighContrast", 1.5, 860, 420, false)]
    [InlineData("Amoled", 1.0, 420, 860, false)]
    [InlineData("Nord", 1.0, 420, 860, false)]
    [InlineData("Terminal", 1.0, 420, 860, false)]
    [InlineData("Sepia", 1.0, 420, 860, false)]
    public async Task ViewsRender_WithThemesAndLargeText(string theme, double scale, int width, int height, bool settings)
    {
        Appearance.Apply(Application.Current!, new() { Theme = theme, TextScale = scale });
        using var vm = new MainViewModel();
        await vm.Settings.LoadAsync();
        vm.Settings.ThemeIndex = AppThemes.IndexOf(theme);
        vm.Settings.TextScale = scale;
        vm.IsSettingsOpen = settings;
        var view = new MainView { DataContext = vm };
        var window = new Window { Content = view, Width = width, Height = height };
        window.Show();
        try
        {
            await Task.Delay(100); // let font fallback invalidate measurement before the captured frame
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
            using var bitmap = window.CaptureRenderedFrame();
            Assert.NotNull(bitmap);
            Assert.Equal(width, bitmap.PixelSize.Width);
            Assert.Equal(height, bitmap.PixelSize.Height);
            Assert.True(view.Bounds.Width > 0);
            if (!settings)
            {
                // The docked key, meters, gains and navigation must fit without text-size changes pushing them off screen.
                foreach (var name in new[] { "NavBar", "PttButton", "MetersGrid", "GainsGrid" })
                {
                    var control = view.FindControl<Control>(name)!;
                    if (!control.IsEffectivelyVisible) continue;
                    var origin = control.TranslatePoint(default, window)!.Value;
                    Assert.True(origin.Y + control.Bounds.Height <= height + 1, $"{name} extends below the window");
                }
            }
            var output = Environment.GetEnvironmentVariable("NODEX_SCREENSHOT_DIR");
            if (!string.IsNullOrWhiteSpace(output))
            {
                Directory.CreateDirectory(output);
                using var file = File.Create(Path.Combine(output, $"{theme}-{scale:F1}-{width}x{height}{(settings ? "-settings" : "")}.png"));
                bitmap.Save(file, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(420, 860, true, false)]
    [InlineData(860, 420, true, true)]
    [InlineData(1050, 760, false, false)]
    public void AudioMeters_LiveInsidePttFrame_AndStayPinnedWhenDocked(int width, int height, bool expectDocked, bool expectSingleRowMeters)
    {
        Appearance.Apply(Application.Current!, new() { Theme = "Dark", TextScale = 1.0 });
        var previousSpeakerSetter = AppServices.SpeakerphoneSetter;
        AppServices.SpeakerphoneSetter = _ => true;
        using var vm = new MainViewModel
        {
            IsSpeakerOn = true,
            MicAudioLevel = 0.25,
            RxAudioLevel = 0.68,
        };
        var view = new MainView { DataContext = vm };
        var window = new Window { Content = view, Width = width, Height = height };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

            var pttCard = view.FindControl<Border>("PttCard")!;
            var pttDock = view.FindControl<Border>("PttDock")!;
            var bodyScroll = view.FindControl<ScrollViewer>("BodyScroll")!;
            var metersGrid = view.FindControl<Grid>("MetersGrid")!;
            var gainsGrid = view.FindControl<Grid>("GainsGrid")!;
            var micBar = view.FindControl<ProgressBar>("MicMeterBar")!;
            var spkBar = view.FindControl<ProgressBar>("SpkMeterBar")!;
            var rxSlider = view.FindControl<Slider>("RxGainSlider")!;
            var txSlider = view.FindControl<Slider>("TxGainSlider")!;
            var autoBtn = view.FindControl<Button>("RxAutoLevelButton")!;
            var pttButton = view.FindControl<Button>("PttButton")!;
            var speakerButton = view.FindControl<Button>("SpeakerButton")!;

            Assert.True(metersGrid.IsEffectivelyVisible);
            Assert.True(gainsGrid.IsEffectivelyVisible);
            Assert.True(micBar.IsEffectivelyVisible);
            Assert.True(spkBar.IsEffectivelyVisible);
            Assert.True(rxSlider.IsEffectivelyVisible);
            Assert.True(txSlider.IsEffectivelyVisible);
            Assert.True(autoBtn.IsEffectivelyVisible);
            Assert.True(speakerButton.IsEffectivelyVisible);

            // MIC/SPK meters and RX/TX gains share the same PttCard frame as PTT and Speaker.
            Assert.Contains(pttCard, metersGrid.GetVisualAncestors());
            Assert.Contains(pttCard, gainsGrid.GetVisualAncestors());
            Assert.Contains(pttCard, rxSlider.GetVisualAncestors());
            Assert.Contains(pttCard, txSlider.GetVisualAncestors());
            Assert.Contains(pttCard, autoBtn.GetVisualAncestors());
            Assert.Contains(pttCard, pttButton.GetVisualAncestors());
            Assert.Contains(pttCard, speakerButton.GetVisualAncestors());

            // Meters sit above RX/TX gains, which sit above the PTT button so a thumb pressing PTT does not cover them.
            var metersOrigin = metersGrid.TranslatePoint(default, window)!.Value;
            var gainsOrigin = gainsGrid.TranslatePoint(default, window)!.Value;
            var pttOrigin = pttButton.TranslatePoint(default, window)!.Value;
            var speakerOrigin = speakerButton.TranslatePoint(default, window)!.Value;
            Assert.True(metersOrigin.Y + metersGrid.Bounds.Height <= gainsOrigin.Y + 1);
            Assert.True(gainsOrigin.Y + gainsGrid.Bounds.Height <= pttOrigin.Y + 1);
            Assert.True(pttOrigin.X + pttButton.Bounds.Width <= speakerOrigin.X + 1,
                $"PTT ({pttOrigin.X:F1}..{pttOrigin.X + pttButton.Bounds.Width:F1}) overlaps Speaker ({speakerOrigin.X:F1}..{speakerOrigin.X + speakerButton.Bounds.Width:F1})");

            if (expectSingleRowMeters)
            {
                Assert.Single(metersGrid.RowDefinitions);
                Assert.Single(gainsGrid.RowDefinitions);
            }
            else
            {
                Assert.Equal(2, metersGrid.RowDefinitions.Count);
                Assert.Equal(2, gainsGrid.RowDefinitions.Count);
            }

            if (expectDocked)
            {
                Assert.True(pttDock.IsVisible);
                Assert.Same(pttCard, pttDock.Child);
                Assert.DoesNotContain(bodyScroll, metersGrid.GetVisualAncestors());
                Assert.DoesNotContain(bodyScroll, gainsGrid.GetVisualAncestors());

                // Scrolling the body must not move the docked meters or gain sliders.
                var beforeY = metersOrigin.Y;
                var beforeGainsY = gainsOrigin.Y;
                bodyScroll.Offset = new Vector(0, 200);
                Dispatcher.UIThread.RunJobs();
                var afterY = metersGrid.TranslatePoint(default, window)!.Value.Y;
                var afterGainsY = gainsGrid.TranslatePoint(default, window)!.Value.Y;
                Assert.Equal(beforeY, afterY, precision: 1);
                Assert.Equal(beforeGainsY, afterGainsY, precision: 1);
            }
            else
            {
                Assert.False(pttDock.IsVisible);
                Assert.Contains(bodyScroll, metersGrid.GetVisualAncestors());
                Assert.Contains(bodyScroll, gainsGrid.GetVisualAncestors());
            }

            var output = Environment.GetEnvironmentVariable("NODEX_SCREENSHOT_DIR");
            if (!string.IsNullOrWhiteSpace(output))
            {
                Directory.CreateDirectory(output);
                using var bitmap = window.CaptureRenderedFrame();
                using var file = File.Create(Path.Combine(output, $"MetersInPtt-{width}x{height}.png"));
                bitmap!.Save(file, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
        }
        finally
        {
            AppServices.SpeakerphoneSetter = previousSpeakerSetter;
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(420, 860)]
    [InlineData(860, 420)]
    [InlineData(1050, 760)]
    public void GainsInPttPanel_RenderBetweenMetersAndPtt_InPhoneAndDesktopLayouts(int width, int height)
    {
        Appearance.Apply(Application.Current!, new() { Theme = "Dark", TextScale = 1.0 });
        using var vm = new MainViewModel { RxGain = 2.0, RxAutoLevel = true, MicGain = 1.5 };
        var view = new MainView { DataContext = vm };
        var window = new Window { Content = view, Width = width, Height = height };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

            var pttCard = view.FindControl<Border>("PttCard")!;
            var metersGrid = view.FindControl<Grid>("MetersGrid")!;
            var gainsGrid = view.FindControl<Grid>("GainsGrid")!;
            var rxSlider = view.FindControl<Slider>("RxGainSlider")!;
            var txSlider = view.FindControl<Slider>("TxGainSlider")!;
            var autoBtn = view.FindControl<Button>("RxAutoLevelButton")!;
            var pttButton = view.FindControl<Button>("PttButton")!;

            Assert.True(gainsGrid.IsEffectivelyVisible);
            Assert.True(rxSlider.IsEffectivelyVisible);
            Assert.True(txSlider.IsEffectivelyVisible);
            Assert.True(autoBtn.IsEffectivelyVisible);
            Assert.Contains("active", autoBtn.Classes);
            Assert.Contains(pttCard, gainsGrid.GetVisualAncestors());

            var txAutoBtn = view.FindControl<Button>("TxAutoLevelButton")!;
            Assert.True(txAutoBtn.IsEffectivelyVisible);
            Assert.Contains("active", txAutoBtn.Classes);
            var txAutoOrigin = txAutoBtn.TranslatePoint(default, window)!.Value;
            var txSliderOrigin = txSlider.TranslatePoint(default, window)!.Value;
            Assert.True(txSliderOrigin.X + txSlider.Bounds.Width <= txAutoOrigin.X + 1, "TX Auto overlaps the TX slider");
            Assert.True(txAutoOrigin.X + txAutoBtn.Bounds.Width <= width + 1, "TX Auto runs off the screen");
            Assert.True(txSlider.Bounds.Width >= 60, $"TX slider too narrow: {txSlider.Bounds.Width:F1}");

            var metersOrigin = metersGrid.TranslatePoint(default, window)!.Value;
            var gainsOrigin = gainsGrid.TranslatePoint(default, window)!.Value;
            var pttOrigin = pttButton.TranslatePoint(default, window)!.Value;
            Assert.True(metersOrigin.Y + metersGrid.Bounds.Height <= gainsOrigin.Y + 1);
            Assert.True(gainsOrigin.Y + gainsGrid.Bounds.Height <= pttOrigin.Y + 1);

            if (width == 420 && height == 860)
            {
                Assert.True(pttButton.Bounds.Height <= 72, $"Expected shortened PTT button <= 72 px, got {pttButton.Bounds.Height:F1}");
                Assert.True(gainsGrid.Bounds.Height <= 68, $"Expected compact RX/TX GainsGrid <= 68 px, got {gainsGrid.Bounds.Height:F1}");
            }

            Assert.True(gainsOrigin.X >= 0 && gainsOrigin.X + gainsGrid.Bounds.Width <= width + 1);
            Assert.True(gainsOrigin.Y >= 0 && gainsOrigin.Y + gainsGrid.Bounds.Height <= height + 1);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(420, 860, "Dark", 1.0)]
    [InlineData(420, 860, "HighContrast", 1.5)]
    [InlineData(1050, 760, "Dark", 1.0)]
    public void LinkSortToggle_RendersCleanlyInPhoneAndDesktopHeaders(int width, int height, string theme, double textScale)
    {
        Appearance.Apply(Application.Current!, new() { Theme = theme, TextScale = textScale });
        using var vm = new MainViewModel();
        vm.LinkItems.Add(new LinkItemViewModel("523800", _ => "KV4S Cloud", _ => { }, _ => { }, _ => { }));
        vm.LinkItems.Add(new LinkItemViewModel("43136", _ => "Ham Radio 2.0 Hub", _ => { }, _ => { }, _ => { }));
        var view = new MainView { DataContext = vm };
        var window = new Window { Content = view, Width = width, Height = height };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

            string buttonName = width < 720 ? "CompactLinkSortButton" : "LinkSortButton";
            var sortBtn = view.FindControl<Button>(buttonName)!;

            Assert.True(sortBtn.IsEffectivelyVisible);
            Assert.Contains("active", sortBtn.Classes);
            Assert.Equal("Sort: Recent", sortBtn.Content);

            var origin = sortBtn.TranslatePoint(default, window)!.Value;
            Assert.True(origin.X >= 0 && origin.X + sortBtn.Bounds.Width <= width + 1,
                $"Expected {buttonName} inside window width {width}, got X={origin.X:F1} W={sortBtn.Bounds.Width:F1}");
            Assert.True(origin.Y >= 0 && origin.Y + sortBtn.Bounds.Height <= height + 1);
            if (textScale <= 1.01)
                Assert.True(sortBtn.Bounds.Height <= 36, $"Expected compact sort button <= 36 px, got {sortBtn.Bounds.Height:F1}");

            vm.ToggleSortLinksByActivityCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
            Assert.Equal("Sort: Fixed", sortBtn.Content);
            Assert.DoesNotContain("active", sortBtn.Classes);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("Dark", 1.0, 420, 860)]
    [InlineData("HighContrast", 1.5, 420, 860)]
    [InlineData("Dark", 1.0, 860, 420)]
    [InlineData("Dark", 1.0, 1050, 760)]
    [InlineData("Light", 1.5, 1050, 760)]
    public async Task StationBadge_RendersCleanlyWithoutOverlap_AcrossPhoneDesktopAndLargeText(
        string theme, double textScale, int width, int height)
    {
        Appearance.Apply(Application.Current!, new() { Theme = theme, TextScale = textScale });
        using var vm = new MainViewModel
        {
            LocalNodeNumber = "523802",
            StationDisplayText = "KV4S · 523802 · NodeX Portable",
            IsAslRegistered = true,
            AslStatusText = "ASL Registered · 1 h 50 min",
            BleStatusText = "BLE PTT: not available"
        };
        var view = new MainView { DataContext = vm };
        var window = new Window { Content = view, Width = width, Height = height };
        window.Show();
        try
        {
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

            Rect BoundsInWindow(Control c) => new(c.TranslatePoint(default, window)!.Value, c.Bounds.Size);
            static bool Overlaps(Rect a, Rect b) =>
                a.Right > b.Left + 1 && b.Right > a.Left + 1 && a.Bottom > b.Top + 1 && b.Bottom > a.Top + 1;

            var header = view.FindControl<Border>("HeaderBorder")!;
            var brand = view.FindControl<Control>("BrandPanel")!;
            var stationBadge = view.FindControl<Border>("StationBadge")!;
            var stationText = view.FindControl<TextBlock>("StationDisplayTextBlock")!;
            var badges = view.FindControl<Control>("BadgesPanel")!;
            var actions = view.FindControl<Control>("HeaderActions")!;

            Assert.True(stationBadge.IsEffectivelyVisible);
            Assert.True(stationText.IsEffectivelyVisible);
            Assert.Equal("KV4S · 523802 · NodeX Portable", stationText.Text);

            var stationRect = BoundsInWindow(stationBadge);
            var headerRect = BoundsInWindow(header);

            Assert.True(stationRect.Left >= 0 && stationRect.Right <= width + 1,
                $"{width}x{height}@{textScale}: StationBadge horizontal bounds {stationRect.Left:F1}..{stationRect.Right:F1} exceeded {width}");
            Assert.True(stationRect.Top >= 0 && stationRect.Bottom <= headerRect.Bottom + 1,
                $"{width}x{height}@{textScale}: StationBadge vertical bounds {stationRect.Top:F1}..{stationRect.Bottom:F1} exceeded HeaderBorder {headerRect.Bottom:F1}");

            Assert.False(Overlaps(stationRect, BoundsInWindow(brand)), $"{width}x{height}@{textScale}: StationBadge overlaps BrandPanel");
            Assert.False(Overlaps(stationRect, BoundsInWindow(badges)), $"{width}x{height}@{textScale}: StationBadge overlaps BadgesPanel");
            Assert.False(Overlaps(stationRect, BoundsInWindow(actions)), $"{width}x{height}@{textScale}: StationBadge overlaps HeaderActions");

            if (textScale <= 1.01)
            {
                Assert.True(stationRect.Height <= 40,
                    $"{width}x{height}@{textScale}: expected single-line compact StationBadge (<= 40 px), got {stationRect.Height:F1}");
            }

            var output = Environment.GetEnvironmentVariable("NODEX_SCREENSHOT_DIR");
            if (!string.IsNullOrWhiteSpace(output))
            {
                Directory.CreateDirectory(output);
                using var bitmap = window.CaptureRenderedFrame();
                using var file = File.Create(Path.Combine(output, $"StationHeader-{theme}-{textScale:F1}-{width}x{height}.png"));
                bitmap!.Save(file, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("Dark", 1.0)]
    [InlineData("HighContrast", 1.5)]
    public async Task CompactLinks_ReorderAndResumeRefresh_RenderTitlesBubbleChartAndCenteredButtons(string theme, double textScale)
    {
        Appearance.Apply(Application.Current!, new() { Theme = theme, TextScale = textScale });
        using var vm = new MainViewModel
        {
            LocalNodeNumber = "523802",
            StationDisplayText = "KV4S · 523802 · NodeX Portable",
            IsAslRegistered = true,
            AslStatusText = "ASL Registered · 4 min",
            BleStatusText = "BLE PTT: not available"
        };

        var pub1 = new LinkItemViewModel("43136", _ => "DoDropIn", _ => { }, _ => { }, _ => { })
        {
            StatusText = "CONNECTED",
            RttText = "RTT 25 ms",
            IsConnected = true,
            LastHeardText = "Last heard 11:44 AM (just now)",
            RemoteLinksText = "Also linked: 57226, 669050, 576333, 606260, 444661 (+41 more)"
        };
        var pub2 = new LinkItemViewModel("60108", _ => "East Coast Hub", _ => { }, _ => { }, _ => { })
        {
            StatusText = "CONNECTED",
            RttText = "RTT 14 ms",
            IsConnected = true,
            LastHeardText = "Last heard 11:36 AM (2 min ago)",
            RemoteLinksText = "Also linked: 49260, 478980, 41271, 682423, 478981"
        };
        var priv = new LinkItemViewModel("523800", _ => "KV4S Cloud", _ => { }, _ => { }, _ => { })
        {
            IsPrivate = true,
            Title = "523800 · KV4S Cloud",
            StatusText = "CONNECTED",
            RttText = "RTT 66 ms",
            IsConnected = true,
            IsTransmitTarget = true,
            LastHeardText = "Not heard yet"
        };
        vm.LinkItems.Add(pub1);
        vm.LinkItems.Add(pub2);
        vm.LinkItems.Add(priv);

        var view = new MainView { DataContext = vm };
        var window = new Window { Content = view, Width = 420, Height = 860 };
        window.Show();
        try
        {
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();

            // Simulate dynamic reordering via RemoveAt + Insert followed by resume refresh.
            var moved = vm.LinkItems[1];
            vm.LinkItems.RemoveAt(1);
            vm.LinkItems.Insert(0, moved);
            AppServices.RequestViewResumeRefresh();
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

            var stationBadge = view.FindControl<Border>("StationBadge")!;
            if (textScale <= 1.01)
                Assert.True(stationBadge.Bounds.Height <= 40, $"Expected compact StationBadge <= 40 px, got {stationBadge.Bounds.Height:F1}");

            var badgesPanel = view.FindControl<Control>("BadgesPanel")!;
            foreach (var pill in badgesPanel.GetVisualChildren().OfType<Border>().Where(b => b.IsEffectivelyVisible))
            {
                var pillOrigin = pill.TranslatePoint(default, window)!.Value;
                foreach (var tb in pill.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible))
                {
                    var tbOrigin = tb.TranslatePoint(default, window)!.Value;
                    Assert.True(pill.Bounds.Width >= tb.Bounds.Width,
                        $"Badge pill width {pill.Bounds.Width:F1} < TextBlock '{tb.Text}' width {tb.Bounds.Width:F1}");
                    Assert.True(tbOrigin.X + tb.Bounds.Width <= pillOrigin.X + pill.Bounds.Width + 1,
                        $"Badge text '{tb.Text}' overflowed pill right edge");
                }
            }

            var compactList = view.FindControl<ItemsControl>("CompactLinksList")!;
            for (int i = 0; i < compactList.ItemCount; i++)
            {
                var container = compactList.ContainerFromIndex(i);
                Assert.NotNull(container);
                var item = vm.LinkItems[i];

                var titleBlock = container!.GetVisualDescendants().OfType<TextBlock>()
                    .FirstOrDefault(t => t.Text == item.Title);
                Assert.NotNull(titleBlock);
                Assert.True(titleBlock!.IsEffectivelyVisible);
                Assert.True(titleBlock.Bounds.Width > 20 && titleBlock.Bounds.Height > 10,
                    $"Expected non-zero Title bounds for '{item.Title}', got {titleBlock.Bounds.Size}");

                if (item.HasBubbleChart)
                {
                    var bubbleLink = container.GetVisualDescendants().OfType<HyperlinkButton>()
                        .FirstOrDefault(h => Equals(h.Content, "Bubble chart ↗"));
                    Assert.NotNull(bubbleLink);
                    Assert.True(bubbleLink!.IsEffectivelyVisible);
                    Assert.True(bubbleLink.Bounds.Width > 20 && bubbleLink.Bounds.Height > 10,
                        $"Expected non-zero Bubble chart bounds for '{item.Title}', got {bubbleLink.Bounds.Size}");
                }

                if (item.CanSelectTransmit)
                {
                    var txButton = container.GetVisualDescendants().OfType<Button>()
                        .FirstOrDefault(b => Equals(b.Content, "Transmit here"));
                    Assert.NotNull(txButton);
                    Assert.Equal(VerticalAlignment.Center, txButton!.VerticalContentAlignment);
                }
            }

            var output = Environment.GetEnvironmentVariable("NODEX_SCREENSHOT_DIR");
            if (!string.IsNullOrWhiteSpace(output))
            {
                Directory.CreateDirectory(output);
                using var bitmap = window.CaptureRenderedFrame();
                using var file = File.Create(Path.Combine(output, $"CompactLinks-{theme}-{textScale:F1}-420x860.png"));
                bitmap!.Save(file, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
        }
        finally { window.Close(); }
    }
}
