using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NodeX.UI;
using NodeX.UI.ViewModels;
using NodeX.UI.Views;

namespace NodeX.Core.Tests;

public class EchoTestUiTests
{
    [AvaloniaTheory]
    [InlineData("Dark", 1.0, 420, 860)]
    [InlineData("Light", 1.5, 420, 860)]
    [InlineData("HighContrast", 1.0, 1050, 760)]
    public async Task EchoTestBlock_ShowsStartThenStop_AndFitsTheCard(string theme, double scale, int width, int height)
    {
        Appearance.Apply(Application.Current!, new() { Theme = theme, TextScale = scale });
        using var vm = new MainViewModel();
        await vm.Settings.LoadAsync();
        vm.IsSettingsOpen = true;
        var view = new MainView { DataContext = vm };
        var window = new Window { Content = view, Width = width, Height = height };
        window.Show();
        try
        {
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();

            var button = view.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == "Echo test");
            Assert.Equal("Start echo test", button.Content);
            var meter = view.GetVisualDescendants().OfType<ProgressBar>()
                .Single(p => AutomationProperties.GetName(p) == "Echo test microphone level");
            Assert.False(meter.IsVisible);

            Save(window, view, button, $"echo-{theme}-{scale:F1}-{width}x{height}-idle.png");

            // What a running test looks like (set directly: the headless platform has no microphone).
            vm.Settings.IsEchoTestRunning = true;
            vm.Settings.EchoTestLevel = 0.6;
            vm.Settings.EchoTestStatus = "Recording… stop talking to hear it back.";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Stop", button.Content);
            Assert.True(meter.IsVisible);

            Save(window, view, button, $"echo-{theme}-{scale:F1}-{width}x{height}-running.png");
            Assert.True(button.Bounds.Width >= 150);
        }
        finally { window.Close(); }
    }

    private static void Save(Window window, MainView view, Control target, string name)
    {
        // Scroll so the whole block (button, status and hint) is on screen.
        var hint = view.GetVisualDescendants().OfType<TextBlock>()
            .First(t => t.Text?.StartsWith("Hear yourself", StringComparison.Ordinal) == true);
        hint.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        Assert.True(target.IsEffectivelyVisible);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        using var bitmap = window.CaptureRenderedFrame();
        Assert.NotNull(bitmap);
        var output = Environment.GetEnvironmentVariable("NODEX_SCREENSHOT_DIR");
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        using var file = File.Create(Path.Combine(output, name));
        bitmap!.Save(file, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }
}
