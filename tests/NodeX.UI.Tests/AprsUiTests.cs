using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NodeX.Core.Aprs;
using NodeX.UI;
using NodeX.UI.ViewModels;
using NodeX.UI.Views;

namespace NodeX.Core.Tests;

public class AprsUiTests
{
    private sealed class NoLocation : ILocationSource
    {
        public Task<GeoFix?> GetFixAsync(CancellationToken cancellationToken = default) => Task.FromResult<GeoFix?>(null);
    }

    [AvaloniaFact]
    public async Task AprsCard_AppearsWhereThereIsALocation_AndOpensItsFields()
    {
        var previous = AppServices.LocationSource;
        AppServices.LocationSource = new NoLocation();
        Appearance.Apply(Application.Current!, new() { Theme = "Dark" });
        using var vm = new MainViewModel();
        await vm.Settings.LoadAsync();
        vm.IsSettingsOpen = true;
        var view = new MainView { DataContext = vm };
        var window = new Window { Content = view, Width = 420, Height = 860 };
        window.Show();
        try
        {
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
            var call = view.GetVisualDescendants().OfType<TextBox>()
                .Single(b => AutomationProperties.GetName(b) == "APRS callsign");
            Assert.False(call.IsEffectivelyVisible);

            vm.Settings.AprsEnabled = true;
            Dispatcher.UIThread.RunJobs();
            var server = view.GetVisualDescendants().OfType<TextBox>()
                .Single(b => AutomationProperties.GetName(b) == "APRS server");
            server.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            Assert.True(call.IsEffectivelyVisible);

            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
            using var bitmap = window.CaptureRenderedFrame();
            var output = Environment.GetEnvironmentVariable("NODEX_SCREENSHOT_DIR");
            if (string.IsNullOrWhiteSpace(output)) return;
            Directory.CreateDirectory(output);
            using var file = File.Create(Path.Combine(output, "aprs-card.png"));
            bitmap!.Save(file, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
        finally
        {
            window.Close();
            AppServices.LocationSource = previous;
        }
    }
}
