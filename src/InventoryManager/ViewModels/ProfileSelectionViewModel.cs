using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;

namespace InventoryManager.ViewModels;

/// <summary>
/// Presents the available inventory management profiles so the user can choose
/// the default profile for a new or active database.
/// </summary>
public sealed partial class ProfileSelectionViewModel : ObservableObject
{
    public ProfileSelectionViewModel(
        IReadOnlyList<InventoryProfileSummary> profiles,
        string? initialProfileKey = null,
        string title = "Choose database profile",
        string prompt = "Choose the default inventory profile for this database. You can still pick and mix types from any profile.",
        string confirmLabel = "OK")
    {
        ArgumentNullException.ThrowIfNull(profiles);

        Profiles = profiles;
        Title = title;
        Prompt = prompt;
        ConfirmLabel = confirmLabel;

        string targetKey = string.IsNullOrWhiteSpace(initialProfileKey)
            ? BuiltInTypes.DefaultProfileKey
            : initialProfileKey.Trim();

        SelectedProfile =
            profiles.FirstOrDefault(profile => string.Equals(profile.Key, targetKey, StringComparison.Ordinal))
            ?? profiles.FirstOrDefault(profile => string.Equals(profile.Key, BuiltInTypes.DefaultProfileKey, StringComparison.Ordinal))
            ?? (profiles.Count > 0 ? profiles[0] : null);
    }

    public string Title { get; }

    public string Prompt { get; }

    public string ConfirmLabel { get; }

    public IReadOnlyList<InventoryProfileSummary> Profiles { get; }

    public string? Result { get; private set; }

    public event Action? CloseRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirm))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial InventoryProfileSummary? SelectedProfile { get; set; }

    public bool CanConfirm => SelectedProfile is not null;

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private void Confirm()
    {
        if (SelectedProfile is null)
        {
            return;
        }

        Result = SelectedProfile.Key;
        CloseRequested?.Invoke();
    }

    [RelayCommand]
    private void Cancel()
    {
        Result = null;
        CloseRequested?.Invoke();
    }
}
