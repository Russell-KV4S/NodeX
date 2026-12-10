using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NodeX.Core.Settings;
using NodeX.UI;
using NodeX.UI.ViewModels;
using NodeX.UI.Views;

namespace NodeX.Core.Tests;

public class ThemeColorUiTests
{
    private static Color Resource(string key) => ((ISolidColorBrush)Application.Current!.Resources[key]!).Color;

    [AvaloniaFact]
    public void CustomColorsApplyToTheirThemeOnly()
    {
        var colors = new Dictionary<string, string> { ["Dark.Cards"] = "#102030" };
        Appearance.Apply(Application.Current!, new() { Theme = "Dark", ThemeColors = colors });
        Assert.Equal(Color.Parse("#102030"), Resource("CardBackgroundBrush"));
        Appearance.Apply(Application.Current!, new() { Theme = "Nord", ThemeColors = colors });
        Assert.NotEqual(Color.Parse("#102030"), Resource("CardBackgroundBrush"));
        Appearance.Apply(Application.Current!, new() { Theme = "Dark" });
    }

    [AvaloniaFact]
    public void UnreadableColorsAreRefused()
    {
        Assert.NotNull(Appearance.ReadabilityProblem(new() { ThemeColors = new() { ["Dark.Text"] = "#161B22" } }));
        Assert.Null(Appearance.ReadabilityProblem(new() { ThemeColors = new() { ["Dark.Text"] = "#FFFFFF" } }));
        foreach (string theme in AppThemes.All)
            Assert.Null(Appearance.ReadabilityProblem(new() { Theme = theme }));
    }

    [AvaloniaFact]
    public async Task SettingsRowsFollowThePickedThemeAndKeepEdits()
    {
        Appearance.Apply(Application.Current!, new() { Theme = "Dark" });
        using var vm = new MainViewModel();
        await vm.Settings.LoadAsync();
        vm.Settings.ThemeIndex = AppThemes.IndexOf("Dark");
        var cards = vm.Settings.ThemeColorRows.Single(r => r.Slot == ThemeColorSlots.Cards);
        cards.Input = "#102030";
        Assert.True(cards.IsCustom);
        vm.Settings.ThemeIndex = AppThemes.IndexOf("Nord");
        Assert.False(cards.IsCustom);
        vm.Settings.ThemeIndex = AppThemes.IndexOf("Dark");
        Assert.Equal("#102030", cards.Hex);

        vm.IsSettingsOpen = true;
        var view = new MainView { DataContext = vm };
        var window = new Window { Content = view, Width = 420, Height = 860 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var expander = view.GetVisualDescendants().OfType<Expander>()
                .Single(e => (e.Header as string) == "Customize this theme's colors");
            expander.IsExpanded = true;
            await Task.Delay(500);
            Dispatcher.UIThread.RunJobs();
            expander.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(view.GetVisualDescendants().OfType<Button>(),
                b => AutomationProperties.GetName(b) == "Cards color, #102030");
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
            using var bitmap = window.CaptureRenderedFrame();
            var output = Environment.GetEnvironmentVariable("NODEX_SCREENSHOT_DIR");
            if (string.IsNullOrWhiteSpace(output)) return;
            Directory.CreateDirectory(output);
            using var file = File.Create(Path.Combine(output, "theme-colors.png"));
            bitmap!.Save(file, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);

            var rowButton = view.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == "Cards color, #102030");
            rowButton.Flyout!.ShowAt(rowButton);
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
            using var picker = window.CaptureRenderedFrame();
            using var pickerFile = File.Create(Path.Combine(output, "theme-picker.png"));
            picker!.Save(pickerFile, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
        finally { window.Close(); }
    }
}
