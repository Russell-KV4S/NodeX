using NodeX.Core.Settings;
using Xunit;

namespace NodeX.Core.Tests;

public class FavoriteColorsTests
{
    [Fact]
    public void Every_picker_position_round_trips()
    {
        for (int i = 0; i <= 6; i++) Assert.Equal(i, FavoriteColors.IndexOf(FavoriteColors.FromIndex(i)));
        for (int i = 0; i < 6; i++) Assert.Equal(i, FavoriteColors.ActiveIndexOf(FavoriteColors.ActiveFromIndex(i)));
    }

    [Fact]
    public void Unknown_names_fall_back_to_the_defaults()
    {
        var s = NodeSettingsValidator.Normalize(new NodeSettings { FavoriteColor = "Mauve", FavoriteActiveColor = null! });
        Assert.Equal(FavoriteColors.Theme, s.FavoriteColor);
        Assert.Equal(FavoriteColors.DefaultActive, s.FavoriteActiveColor);
    }
}

public class ThemeColorSlotsTests
{
    [Fact]
    public void Only_known_themes_slots_and_hex_values_are_kept()
    {
        var cleaned = ThemeColorSlots.Clean(new Dictionary<string, string>
        {
            ["Dark.Cards"] = "#aabbcc", ["System.Cards"] = "#000000", ["Dark.Nope"] = "#000000",
            ["Nord.Text"] = "red", ["junk"] = "#000000"
        });
        Assert.Equal("#AABBCC", Assert.Single(cleaned).Value);
    }
}
