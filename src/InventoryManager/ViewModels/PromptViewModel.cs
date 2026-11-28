using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace InventoryManager.ViewModels;

/// <summary>A small confirmation, message, or error dialog.</summary>
public sealed partial class PromptViewModel : ObservableObject
{
    public PromptViewModel(
        string title,
        string message,
        string confirmText,
        string cancelText = "Cancel",
        bool showCancel = true)
    {
        Title = title;
        Message = message;
        ConfirmText = confirmText;
        CancelText = cancelText;
        ShowCancel = showCancel;
    }

    public string Title { get; }

    public string Message { get; }

    public string ConfirmText { get; }

    public string CancelText { get; }

    public bool ShowCancel { get; }

    public bool Result { get; private set; }

    public event Action? CloseRequested;

    [RelayCommand]
    private void Confirm()
    {
        Result = true;
        CloseRequested?.Invoke();
    }

    [RelayCommand]
    private void Cancel()
    {
        Result = false;
        CloseRequested?.Invoke();
    }
}
