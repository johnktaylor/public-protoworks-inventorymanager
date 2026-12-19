using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace InventoryManager.ViewModels;

/// <summary>
/// Options shown before writing a JSON Lines export. Attachments are excluded
/// by default so exports stay compact text snapshots unless the user opts in.
/// </summary>
public sealed partial class ExportOptionsViewModel : ObservableObject
{
    public ExportOptionsViewModel(string destinationPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        DestinationPath = destinationPath;
    }

    public string DestinationPath { get; }

    [ObservableProperty]
    public partial bool IncludeAttachments { get; set; }

    /// <summary>
    /// <c>true</c> or <c>false</c> when confirmed (whether to include attachments);
    /// <c>null</c> when cancelled.
    /// </summary>
    public bool? Result { get; private set; }

    public event Action? CloseRequested;

    [RelayCommand]
    private void Export()
    {
        Result = IncludeAttachments;
        CloseRequested?.Invoke();
    }

    [RelayCommand]
    private void Cancel()
    {
        Result = null;
        CloseRequested?.Invoke();
    }
}
