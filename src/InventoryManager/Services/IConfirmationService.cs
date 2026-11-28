namespace InventoryManager.Services;

/// <summary>
/// Yes/no questions and informational or error messages. Keeping this behind
/// an interface lets view models run in tests without any windows.
/// </summary>
public interface IConfirmationService
{
    Task<bool> ConfirmAsync(
        string title,
        string message,
        string confirmText = "Continue",
        string cancelText = "Cancel");

    Task ShowMessageAsync(string title, string message);

    Task ShowErrorAsync(string title, string message);
}
