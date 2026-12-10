namespace NodeX.Core.Settings;

/// <summary>
/// The parts of a theme the user may recolour. Choices are kept per theme (<c>"Dark.Cards" → "#102030"</c>) so
/// switching theme still changes the look. Transmit, receive and warning colours are not offered: they carry meaning.
/// </summary>
public static class ThemeColorSlots
{
    public const string Background = "Background";
    public const string Cards = "Cards";
    public const string Header = "Header";
    public const string Text = "Text";
    public const string SecondaryText = "SecondaryText";
    public const string Accent = "Accent";
    public const string Buttons = "Buttons";

    /// <summary>Every slot with its on-screen name, in the order Settings shows them.</summary>
    public static readonly IReadOnlyList<(string Slot, string Label)> All =
    [
        (Background, "Background"), (Cards, "Cards"), (Header, "Header"), (Text, "Main text"),
        (SecondaryText, "Secondary text"), (Accent, "Accent"), (Buttons, "Soft buttons")
    ];

    public static string Key(string theme, string slot) => $"{theme}.{slot}";

    /// <summary>True for exactly <c>#RRGGBB</c>.</summary>
    public static bool IsHex(string? value) =>
        value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(char.IsAsciiHexDigit);

    /// <summary>Drops anything that is not a known theme and slot with a colour.</summary>
    public static Dictionary<string, string> Clean(IReadOnlyDictionary<string, string>? colors)
    {
        var result = new Dictionary<string, string>();
        foreach (var (key, value) in colors ?? new Dictionary<string, string>())
        {
            string[] parts = key.Split('.');
            if (parts.Length == 2 && parts[0] != AppThemes.System && AppThemes.IsValid(parts[0])
                && All.Any(s => s.Slot == parts[1]) && IsHex(value))
                result[key] = value.ToUpperInvariant();
        }
        return result;
    }
}
