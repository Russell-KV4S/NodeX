namespace NodeX.Core.Settings;

/// <summary>
/// The colours offered for favourite buttons, in picker order. A saved value is the name; <see cref="Theme"/> means
/// "whatever the theme uses" and is offered for quiet favourites only, since a node in use has to stand out.
/// </summary>
public static class FavoriteColors
{
    public const string Theme = "Theme";
    public const string DefaultActive = "Green";

    private static readonly (string Name, string Hex)[] Colors =
    [
        ("Green", "#22C55E"), ("Blue", "#3B82F6"), ("Amber", "#F59E0B"),
        ("Red", "#EF4444"), ("Purple", "#A855F7"), ("Pink", "#EC4899")
    ];

    /// <summary>The colour as <c>#RRGGBB</c>, or null for <see cref="Theme"/> or an unknown name.</summary>
    public static string? Hex(string? name) => Colors.FirstOrDefault(c => c.Name == name).Hex;

    /// <summary>Picker position for a quiet favourite: 0 is <see cref="Theme"/>, then the colours.</summary>
    public static int IndexOf(string? name) => Array.FindIndex(Colors, c => c.Name == name) + 1;

    public static string FromIndex(int index) => index >= 1 && index <= Colors.Length ? Colors[index - 1].Name : Theme;

    /// <summary>Picker position for a favourite in use (no <see cref="Theme"/> entry).</summary>
    public static int ActiveIndexOf(string? name) => Math.Max(0, IndexOf(name) - 1);

    public static string ActiveFromIndex(int index) => index >= 0 && index < Colors.Length ? Colors[index].Name : DefaultActive;
}
