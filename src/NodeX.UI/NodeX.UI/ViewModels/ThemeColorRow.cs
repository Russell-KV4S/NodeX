using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NodeX.Core.Settings;

namespace NodeX.UI.ViewModels;

/// <summary>One colour in a swatch grid.</summary>
public sealed record SwatchChoice(string Hex, IBrush Brush, IRelayCommand Pick);

/// <summary>One recolourable part of the theme being edited.</summary>
public sealed partial class ThemeColorRow : ObservableObject
{
    private static readonly string[] Presets =
    [
        "#000000", "#0D1117", "#161B22", "#1F2937", "#374151", "#6B7280", "#D1D5DB", "#F3F4F6", "#FFFFFF",
        "#450A0A", "#7C2D12", "#713F12", "#14532D", "#134E4A", "#0C4A6E", "#1E3A8A", "#4C1D95", "#831843",
        "#EF4444", "#F97316", "#F59E0B", "#22C55E", "#14B8A6", "#06B6D4", "#3B82F6", "#A855F7", "#EC4899",
        "#FECACA", "#FED7AA", "#FEF3C7", "#DCFCE7", "#CCFBF1", "#CFFAFE", "#DBEAFE", "#F3E8FF", "#FCE7F3"
    ];

    private readonly Action<string, string?> _changed;
    private string _themeHex = "#000000";
    private string? _custom;

    public ThemeColorRow(string slot, string label, Action<string, string?> changed)
    {
        Slot = slot;
        Label = label;
        _changed = changed;
        Swatches = Presets
            .Select(hex => new SwatchChoice(hex, new SolidColorBrush(Color.Parse(hex)), new RelayCommand(() => Set(hex))))
            .ToList();
    }

    public string Slot { get; }
    public string Label { get; }
    public IReadOnlyList<SwatchChoice> Swatches { get; }

    public string Hex => _custom ?? _themeHex;
    public IBrush Brush => new SolidColorBrush(Color.Parse(Hex));
    public bool IsCustom => _custom != null;
    public string State => IsCustom ? Hex : "Theme color";
    public string AutomationName => $"{Label} color, {State}";

    /// <summary>The hex box: a complete #RRGGBB takes effect, anything else is still being typed.</summary>
    public string Input
    {
        get => Hex;
        set
        {
            string text = (value ?? "").Trim();
            if (!text.StartsWith('#')) text = "#" + text;
            if (ThemeColorSlots.IsHex(text) && !string.Equals(text, Hex, StringComparison.OrdinalIgnoreCase)) Set(text);
        }
    }

    /// <summary>Shows another theme's colours without counting as a change.</summary>
    public void Load(string themeHex, string? custom)
    {
        _themeHex = themeHex;
        _custom = custom;
        Refresh();
    }

    [RelayCommand]
    private void UseThemeColor() => Set(null);

    private void Set(string? hex)
    {
        _custom = hex?.ToUpperInvariant();
        _changed(Slot, _custom);
        Refresh();
    }

    private void Refresh() => OnPropertyChanged(string.Empty);
}
