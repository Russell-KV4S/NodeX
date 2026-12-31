using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NodeX.Core.Settings;

namespace NodeX.UI.ViewModels;

/// <summary>
/// One row of "Run another node" in Settings: a profile, the button that opens it and, for an extra profile, a
/// Remove button that asks once more before deleting it (§4.11).
/// </summary>
public sealed partial class ProfileEntry(string? name, Action<string?> open, Action<ProfileEntry>? remove = null) : ObservableObject
{
    /// <summary>The profile; null is the main NodeX.</summary>
    public string? Name { get; } = name;

    public string DisplayName => AppProfiles.DisplayName(Name);

    public IRelayCommand OpenCommand { get; } = new RelayCommand(() => open(name));

    /// <summary>Only an extra profile can be removed; the main NodeX never can.</summary>
    public bool CanRemove => Name != null && remove != null;

    /// <summary>True after Remove was pressed: the row asks "Delete … ?" with Delete and Keep.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRemoveButton))]
    public partial bool IsConfirmingRemove { get; set; }

    public bool ShowRemoveButton => CanRemove && !IsConfirmingRemove;

    public string ConfirmRemoveText =>
        $"Delete \"{DisplayName}\"? Its node number, password, favourites, logs and Audio Replay recordings on this PC go with it.";

    [RelayCommand]
    private void AskRemove()
    {
        if (CanRemove) IsConfirmingRemove = true;
    }

    [RelayCommand]
    private void KeepProfile() => IsConfirmingRemove = false;

    [RelayCommand]
    private void ConfirmRemove()
    {
        if (!CanRemove || !IsConfirmingRemove) return;
        IsConfirmingRemove = false;
        remove!(this);
    }
}
