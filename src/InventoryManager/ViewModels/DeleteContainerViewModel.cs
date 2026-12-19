using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InventoryManager.Core.Models;

namespace InventoryManager.ViewModels;

/// <summary>
/// The delete-container choice: remove the whole subtree, or keep the direct
/// children by moving them to Unallocated. The dialog is itself the
/// confirmation and shows the exact counts.
/// </summary>
public sealed partial class DeleteContainerViewModel : ObservableObject
{
    public DeleteContainerViewModel(string containerName, SubtreeSummary summary)
    {
        ContainerName = containerName;

        DeleteContentsLabel =
            $"Delete everything: {Plural(summary.ContainerCount, "container", "containers")} and " +
            $"{Plural(summary.ItemCount, "item", "items")}.";

        KeepContentsLabel =
            $"Keep contents: move {Plural(summary.DirectChildContainerCount, "container", "containers")} and " +
            $"{Plural(summary.DirectChildItemCount, "item", "items")} to Unallocated.";

        DeleteContents = true;
        KeepContents = false;
    }

    public string ContainerName { get; }

    public string DeleteContentsLabel { get; }

    public string KeepContentsLabel { get; }

    public string PreviewText => DeleteContents == true
        ? "The container, every descendant container, and every item in the subtree will be deleted."
        : "Only this container is deleted. Its direct children move to Unallocated; their own descendants stay attached.";

    public ContainerDeleteMode? Result { get; private set; }

    public event Action? CloseRequested;

    [ObservableProperty]
    public partial bool? DeleteContents { get; set; }

    [ObservableProperty]
    public partial bool? KeepContents { get; set; }

    partial void OnDeleteContentsChanged(bool? value)
    {
        if (value == true)
        {
            KeepContents = false;
        }

        OnPropertyChanged(nameof(PreviewText));
    }

    partial void OnKeepContentsChanged(bool? value)
    {
        if (value == true)
        {
            DeleteContents = false;
        }

        OnPropertyChanged(nameof(PreviewText));
    }

    [RelayCommand]
    private void Confirm()
    {
        Result = DeleteContents == true
            ? ContainerDeleteMode.DeleteContents
            : ContainerDeleteMode.ReparentChildren;

        CloseRequested?.Invoke();
    }

    [RelayCommand]
    private void Cancel()
    {
        Result = null;
        CloseRequested?.Invoke();
    }

    private static string Plural(int count, string singular, string plural) =>
        count == 1 ? $"1 {singular}" : $"{count} {plural}";
}
