using System.Text;

namespace NodeX.Core.Settings;

/// <summary>
/// Desktop profiles (§4.11): each profile is a separate NodeX with its own data folder, so one PC can run NodeX
/// twice as two different nodes (own node number, password, favourites, audio devices, logs, history).
/// The main profile (name <c>null</c>) uses the original folder, so existing installs are unchanged; another profile
/// lives in <c>&lt;app data&gt;/NodeX/profiles/&lt;name&gt;</c> and is chosen with <c>--profile &lt;name&gt;</c>.
/// Phones always use the main profile.
/// </summary>
public static class AppProfiles
{
    /// <summary>Longest profile name accepted.</summary>
    public const int MaxNameLength = 24;

    /// <summary>Most extra profiles offered (the main one not counted).</summary>
    public const int MaxProfiles = 8;

    /// <summary>Command-line switch that picks a profile.</summary>
    public const string Switch = "--profile";

    private static string? _current;
    private static string? _rootOverride;

    /// <summary>The profile this process uses; null is the main profile.</summary>
    public static string? Current => _current;

    /// <summary>The name shown to the user for <paramref name="name"/> ("Main" for the main profile).</summary>
    public static string DisplayName(string? name) => name ?? "Main";

    /// <summary>Picks the profile for this process. Call once at startup, before any settings are read.</summary>
    public static void Use(string? name)
    {
        if (name != null && !IsValidName(name, out string? error)) throw new ArgumentException(error, nameof(name));
        _current = Normalize(name);
    }

    /// <summary>Test hook: replaces the app-data root (null restores the real one).</summary>
    internal static void SetRootForTests(string? root) => _rootOverride = root;

    /// <summary><c>&lt;app data&gt;/NodeX</c>: the main profile's folder and the parent of <c>profiles</c>.</summary>
    public static string RootDirectory
    {
        get
        {
            if (_rootOverride != null) return _rootOverride;
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(root)) root = AppContext.BaseDirectory;
            return Path.Combine(root, "NodeX");
        }
    }

    public static string ProfilesDirectory => Path.Combine(RootDirectory, "profiles");

    /// <summary>The data folder of <paramref name="name"/> (null = main profile).</summary>
    public static string DirectoryFor(string? name) =>
        Normalize(name) is { } n ? Path.Combine(ProfilesDirectory, n) : RootDirectory;

    /// <summary>The data folder this process uses.</summary>
    public static string CurrentDirectory => DirectoryFor(_current);

    /// <summary>
    /// A profile name is 1–<see cref="MaxNameLength"/> letters, digits, spaces, '-' or '_', and not "Main"
    /// (that is the original profile). Names are compared without regard to case.
    /// </summary>
    public static bool IsValidName(string? name, out string? error)
    {
        string n = (name ?? "").Trim();
        if (n.Length == 0) { error = "Enter a name, for example Node 2."; return false; }
        if (n.Length > MaxNameLength) { error = $"Use {MaxNameLength} characters or fewer."; return false; }
        foreach (char ch in n)
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is ' ' or '-' or '_'))
            {
                error = "Use only letters, numbers, spaces, - and _.";
                return false;
            }
        }
        if (string.Equals(n, "Main", StringComparison.OrdinalIgnoreCase))
        {
            error = "\"Main\" is the original NodeX; choose another name.";
            return false;
        }
        error = null;
        return true;
    }

    /// <summary>Trims a name and collapses repeated spaces; null or blank stays null (main profile).</summary>
    public static string? Normalize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var sb = new StringBuilder();
        foreach (string part in name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(part);
        }
        return sb.ToString();
    }

    /// <summary>The extra profiles that exist on this PC (folders under <see cref="ProfilesDirectory"/>), sorted.</summary>
    public static IReadOnlyList<string> List()
    {
        try
        {
            if (!Directory.Exists(ProfilesDirectory)) return [];
            return Directory.GetDirectories(ProfilesDirectory)
                .Select(Path.GetFileName)
                .Where(n => n != null && IsValidName(n, out _))
                .Select(n => n!)
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>True when <paramref name="name"/> already exists (any case).</summary>
    public static bool Exists(string name) =>
        List().Any(p => string.Equals(p, Normalize(name), StringComparison.OrdinalIgnoreCase));

    /// <summary>Creates the folder of a new profile and returns its normalized name.</summary>
    public static string Create(string name)
    {
        if (!IsValidName(name, out string? error)) throw new ArgumentException(error, nameof(name));
        string n = Normalize(name)!;
        Directory.CreateDirectory(DirectoryFor(n));
        return n;
    }

    /// <summary>
    /// Deletes an extra profile and everything in its folder (settings, password, logs, history). The main profile
    /// cannot be deleted. Close that profile's window first; deleting a missing profile does nothing.
    /// </summary>
    public static void Delete(string name)
    {
        if (!IsValidName(name, out string? error)) throw new ArgumentException(error, nameof(name));
        // Use the folder's own spelling: names compare without case, but Linux and macOS folders may not.
        string? existing = List().FirstOrDefault(p => string.Equals(p, Normalize(name), StringComparison.OrdinalIgnoreCase));
        if (existing == null) return;
        string dir = Path.GetFullPath(DirectoryFor(existing));
        string parent = Path.GetFullPath(ProfilesDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        // Never reach outside "profiles" (IsValidName already rules out separators and "..").
        if (!string.Equals(Path.GetDirectoryName(dir), parent, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("That is not an extra NodeX.", nameof(name));
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    /// <summary>"Node 2", "Node 3"… the first that does not exist yet.</summary>
    public static string SuggestName()
    {
        var existing = List();
        for (int i = 2; ; i++)
        {
            string candidate = $"Node {i}";
            if (!existing.Any(p => string.Equals(p, candidate, StringComparison.OrdinalIgnoreCase))) return candidate;
        }
    }

    /// <summary>
    /// Reads <c>--profile &lt;name&gt;</c> or <c>--profile=&lt;name&gt;</c> from the command line. Returns null for the main
    /// profile; <paramref name="error"/> is set when the switch is there but the name is not usable.
    /// </summary>
    public static string? ParseArgs(IReadOnlyList<string> args, out string? error)
    {
        error = null;
        for (int i = 0; i < args.Count; i++)
        {
            string a = args[i];
            string? value = null;
            if (string.Equals(a, Switch, StringComparison.OrdinalIgnoreCase))
                value = i + 1 < args.Count ? args[i + 1] : "";
            else if (a.StartsWith(Switch + "=", StringComparison.OrdinalIgnoreCase))
                value = a[(Switch.Length + 1)..];
            else
                continue;

            if (string.Equals(value?.Trim(), "Main", StringComparison.OrdinalIgnoreCase)) return null;
            if (!IsValidName(value, out error)) return null;
            return Normalize(value);
        }
        return null;
    }

    /// <summary>A short ASCII key for <paramref name="name"/>, for pipe and mutex names (case-insensitive).</summary>
    public static string Key(string? name) =>
        Normalize(name) is { } n ? n.ToLowerInvariant().Replace(' ', '_') : "main";
}
