using System.Net;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NodeX.UI;
using NodeX.UI.ViewModels;
using NodeX.UI.Views;

namespace NodeX.Core.Tests;

public class ActiveFavoriteUiTests
{
    private sealed class Page : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""<table><tr><td><a href="/stats/2000">2000</a></td></tr></table>""")
            });
    }

    [AvaloniaTheory]
    [InlineData("Dark", "Theme", "Green", "#00000000", "#22C55E")]
    [InlineData("Light", "Theme", "Green", "#00000000", "#22C55E")]
    [InlineData("HighContrast", "Blue", "Amber", "#663B82F6", "#F59E0B")]
    public async Task ActiveFavoriteIsMarked(string theme, string color, string activeColor, string quietBorder, string activeBorder)
    {
        Appearance.Apply(Application.Current!, new() { Theme = theme, FavoriteColor = color, FavoriteActiveColor = activeColor });
        using var vm = new MainViewModel(AppServices.Runtime, keyedNodes: new KeyedNodes(new HttpClient(new Page())));
        vm.FavoriteNodes.Clear();
        var active = new FavoriteItem("2000", "ASL Hub");
        var quiet = new FavoriteItem("27339", "East Coast Reflector");
        vm.FavoriteNodes.Add(active);
        vm.FavoriteNodes.Add(quiet);
        var view = new MainView { DataContext = vm };
        var window = new Window { Content = view, Width = 1050, Height = 760 };
        window.Show();
        try
        {
            await vm.RefreshFavoriteActivityAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.True(active.IsActive);
            Assert.False(quiet.IsActive);
            Assert.EndsWith("active now", active.AutomationName);

            // The favourites list is only laid out when the config has favourites; show it for the test items.
            var list = view.FindControl<ItemsControl>("FavoritesList")!;
            list.IsVisible = true;
            ((Control)list.Parent!).IsVisible = true;
            Dispatcher.UIThread.RunJobs();
            list.BringIntoView();
            Dispatcher.UIThread.RunJobs();

            var buttons = list.GetVisualDescendants().OfType<Button>().ToList();
            Assert.Equal(2, buttons.Count);
            Color Border(Button b) => ((ISolidColorBrush)b.GetVisualDescendants().OfType<ContentPresenter>()
                .First(p => p.Name == "PART_ContentPresenter").BorderBrush!).Color;
            Assert.Equal(Color.Parse(activeBorder), Border(buttons[0]));
            Assert.Equal(Color.Parse(quietBorder), Border(buttons[1]));

            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
            using var bitmap = window.CaptureRenderedFrame();
            var output = Environment.GetEnvironmentVariable("NODEX_SCREENSHOT_DIR");
            if (string.IsNullOrWhiteSpace(output)) return;
            Directory.CreateDirectory(output);
            using var file = File.Create(Path.Combine(output, $"active-favorite-{theme}.png"));
            bitmap!.Save(file, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
        finally { window.Close(); }
    }
}
