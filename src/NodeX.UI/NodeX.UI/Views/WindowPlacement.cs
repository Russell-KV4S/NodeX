using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using NodeX.Core.Settings;

namespace NodeX.UI.Views;

/// <summary>
/// Desktop only: remembers the main window's position, size and maximized state between runs.
/// Kept in its own small file in the profile's data folder (not in settings.json) so settings
/// export/backup stay free of machine-specific screen geometry.
/// </summary>
internal static class WindowPlacement
{
    private sealed record Saved(int X, int Y, double Width, double Height, bool Maximized);

    private static string FilePath => Path.Combine(JsonFileSettingsStore.DefaultDirectory, "window.json");

    /// <summary>Applies the saved placement (if any) and starts tracking changes to save on close.</summary>
    public static void Attach(Window window)
    {
        var saved = Load();
        if (saved is not null)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Width = Math.Max(saved.Width, window.MinWidth);
            window.Height = Math.Max(saved.Height, window.MinHeight);
            window.Position = new PixelPoint(saved.X, saved.Y);
            if (saved.Maximized) window.WindowState = WindowState.Maximized;
        }

        // Last bounds seen while in the normal state, so a maximized close still restores to the normal size.
        var normal = saved is null ? null : new Saved(saved.X, saved.Y, saved.Width, saved.Height, false);
        void Track()
        {
            if (window.WindowState == WindowState.Normal)
                normal = new Saved(window.Position.X, window.Position.Y, window.Width, window.Height, false);
        }

        window.Opened += (_, _) =>
        {
            // A monitor may have been unplugged since last time: fall back to centred if the window is off-screen.
            if (saved is not null && window.Screens is { } screens
                && !screens.All.Any(s => s.WorkingArea.Intersects(new PixelRect(window.Position, new PixelSize(
                       Math.Max(1, (int)(window.Width * window.DesktopScaling)), 80)))))
            {
                window.WindowState = WindowState.Normal;
                if (screens.Primary is { } p)
                {
                    var w = (int)(window.Width * window.DesktopScaling);
                    var h = (int)(window.Height * window.DesktopScaling);
                    window.Position = new PixelPoint(
                        p.WorkingArea.X + Math.Max(0, (p.WorkingArea.Width - w) / 2),
                        p.WorkingArea.Y + Math.Max(0, (p.WorkingArea.Height - h) / 2));
                }
            }
            Track();
        };
        window.PositionChanged += (_, _) => Track();
        window.SizeChanged += (_, _) => Track();
        window.Closing += (_, _) =>
        {
            Track();
            if (normal is null) return;
            Save(normal with { Maximized = window.WindowState == WindowState.Maximized });
        };
    }

    private static Saved? Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var s = JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath));
            return s is { Width: > 100, Height: > 100 } ? s : null;
        }
        catch (Exception) { return null; }
    }

    private static void Save(Saved s)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(s));
        }
        catch (Exception) { /* best effort; never block closing */ }
    }
}
