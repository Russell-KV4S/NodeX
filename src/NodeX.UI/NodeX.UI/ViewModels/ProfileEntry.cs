using System;
using CommunityToolkit.Mvvm.Input;
using NodeX.Core.Settings;

namespace NodeX.UI.ViewModels;

/// <summary>One row of "Run another node" in Settings: a profile and the button that opens it (§4.11).</summary>
public sealed class ProfileEntry(string? name, Action<string?> open)
{
    /// <summary>The profile; null is the main NodeX.</summary>
    public string? Name { get; } = name;

    public string DisplayName => AppProfiles.DisplayName(Name);

    public IRelayCommand OpenCommand { get; } = new RelayCommand(() => open(name));
}
