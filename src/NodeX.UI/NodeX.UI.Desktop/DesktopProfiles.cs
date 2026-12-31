using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using NodeX.Core.Settings;

namespace NodeX.UI.Desktop;

/// <summary>Opens another NodeX profile in its own window, and on Windows puts a shortcut to it on the desktop (§4.11).</summary>
internal static class DesktopProfiles
{
    /// <summary>Starts this same program for <paramref name="profile"/> (null = main). Returns an error message, or null.</summary>
    public static string? Open(string? profile)
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return "NodeX could not find its own program file to start another window.";
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) ?? "" };
            if (AppProfiles.Normalize(profile) is { } name)
            {
                psi.ArgumentList.Add(AppProfiles.Switch);
                psi.ArgumentList.Add(name);
            }
            Process.Start(psi);
            return null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return "Could not open the other window: " + ex.Message;
        }
    }

    /// <summary>
    /// Windows only: creates (or refreshes) "NodeX - &lt;name&gt;" on the desktop, which opens that profile.
    /// Returns an error message, or null.
    /// </summary>
    public static string? CreateDesktopShortcut(string profile)
    {
        if (!OperatingSystem.IsWindows()) return "Desktop shortcuts are only made on Windows.";
        string? name = AppProfiles.Normalize(profile);
        string? exe = Environment.ProcessPath;
        if (name == null || string.IsNullOrEmpty(exe)) return "Could not make the shortcut.";
        try
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string path = Path.Combine(desktop, $"NodeX - {name}.lnk");

            Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return "Windows Script Host is not available, so no shortcut was made.";
            object shell = Activator.CreateInstance(shellType)!;
            object link = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, [path])!;
            Type lt = link.GetType();
            void Set(string prop, string value) => lt.InvokeMember(prop, BindingFlags.SetProperty, null, link, [value]);
            Set("TargetPath", exe);
            Set("Arguments", $"{AppProfiles.Switch} \"{name}\"");
            Set("WorkingDirectory", Path.GetDirectoryName(exe) ?? "");
            Set("IconLocation", exe + ",0");
            Set("Description", $"NodeX as {name}");
            lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
            return null;
        }
        catch (Exception ex)
        {
            NodeX.Core.Diagnostics.DiagnosticLog.Default.Info("profiles", "Desktop shortcut failed: " + ex.Message);
            return "Could not make the desktop shortcut: " + (ex.InnerException ?? ex).Message;
        }
    }

    /// <summary>
    /// Windows only: deletes "NodeX - &lt;name&gt;" from the desktop after its profile was removed. A missing shortcut
    /// is fine. Returns an error message, or null.
    /// </summary>
    public static string? RemoveDesktopShortcut(string profile)
    {
        if (!OperatingSystem.IsWindows()) return null;
        string? name = AppProfiles.Normalize(profile);
        if (name == null) return null;
        try
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"NodeX - {name}.lnk");
            if (File.Exists(path)) File.Delete(path);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            NodeX.Core.Diagnostics.DiagnosticLog.Default.Info("profiles", "Removing the desktop shortcut failed: " + ex.Message);
            return $"\"{name}\" was removed, but its desktop shortcut could not be deleted: " + ex.Message;
        }
    }
}
