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

public class UpdatePromptUiTests
{
    /// <summary>
    /// 2026-12-08 phone report: the update prompt's red button read "Disconnect &amp; upda" because Cancel took half
    /// the row. The buttons are now stacked full width and the label wraps; it must never be cut off.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("Dark", 1.0, 360, 780)]
    [InlineData("Light", 1.5, 360, 780)]
    [InlineData("Dark", 1.0, 420, 860)]
    [InlineData("HighContrast", 1.5, 1050, 760)]
    public async Task DisconnectAndUpdate_LabelIsNeverCutOff(string theme, double scale, int width, int height)
    {
        Appearance.Apply(Application.Current!, new() { Theme = theme, TextScale = scale });
        using var vm = new MainViewModel();
        await vm.Settings.LoadAsync();
        vm.IsSettingsOpen = true;
        var updates = vm.Settings.Updates;
        updates.DisconnectPromptText = "Disconnect 2 linked nodes now to download and install NodeX 1.46?";
        updates.IsConfirmingDisconnect = true;
        var view = new MainView { DataContext = vm };
        var window = new Window { Content = view, Width = width, Height = height };
        window.Show();
        try
        {
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();

            // The App updates card only shows in the sideload edition; show it here regardless.
            var title = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "App updates");
            var card = title.GetVisualAncestors().OfType<Border>().First(b => b.Classes.Contains("card"));
            card.IsVisible = true;
            Dispatcher.UIThread.RunJobs();

            var red = view.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == "Disconnect and update");
            var cancel = view.GetVisualDescendants().OfType<Button>()
                .Single(b => b.Content as string == "Cancel" && b.GetVisualAncestors().Contains(card));
            cancel.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

            var label = (TextBlock)red.Content!;
            Assert.True(red.IsEffectivelyVisible && cancel.IsEffectivelyVisible);
            // Full width, one under the other.
            Assert.True(Math.Abs(red.Bounds.Width - cancel.Bounds.Width) < 1);
            Assert.True(cancel.TranslatePoint(default, red)!.Value.Y >= red.Bounds.Height);
            // The whole label fits: no line is wider than the space the button gives it.
            Assert.True(label.Bounds.Width <= red.Bounds.Width - red.Padding.Left - red.Padding.Right + 1);
            Assert.True(label.TextLayout.TextLines.All(l => l.WidthIncludingTrailingWhitespace <= label.Bounds.Width + 1));

            using var bitmap = window.CaptureRenderedFrame();
            Assert.NotNull(bitmap);
            var output = Environment.GetEnvironmentVariable("NODEX_SCREENSHOT_DIR");
            if (!string.IsNullOrWhiteSpace(output))
            {
                Directory.CreateDirectory(output);
                using var file = File.Create(Path.Combine(output, $"update-{theme}-{scale:F1}-{width}x{height}.png"));
                bitmap!.Save(file, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
        }
        finally
        {
            updates.IsConfirmingDisconnect = false;
            updates.DisconnectPromptText = "";
            window.Close();
        }
    }
}
