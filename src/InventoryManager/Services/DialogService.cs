using Avalonia.Controls;
using InventoryManager.Converters;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Models;
using InventoryManager.ViewModels;
using InventoryManager.Views.Dialogs;

namespace InventoryManager.Services;

/// <summary>
/// Avalonia implementation of the dialog and confirmation seams. This is the
/// only place that constructs dialog windows.
/// </summary>
public sealed class DialogService : IDialogService, IConfirmationService
{
    private readonly WindowOwner _owner;
    private readonly ProfileIconGeometryCache? _iconGeometryCache;

    public DialogService(
        WindowOwner owner,
        IInventoryProfileCatalog? profileCatalog = null,
        ProfileIconGeometryCache? iconGeometryCache = null)
    {
        _owner = owner;
        _iconGeometryCache = iconGeometryCache
            ?? (profileCatalog is null ? null : new ProfileIconGeometryCache(profileCatalog));
    }

    public async Task<bool> ConfirmAsync(
        string title,
        string message,
        string confirmText = "Continue",
        string cancelText = "Cancel")
    {
        return await ShowPromptAsync(
            new PromptViewModel(title, message, confirmText, cancelText),
            _owner.RequireWindow());
    }

    public Task ShowMessageAsync(string title, string message) =>
        ShowMessageCoreAsync(title, message);

    public Task ShowErrorAsync(string title, string message) =>
        ShowMessageCoreAsync(title, message);

    public async Task<bool> ShowItemEditorAsync(ItemEditorViewModel viewModel)
    {
        ItemEditorWindow window = new();
        AttachProfileCatalog(window);
        window.DataContext = viewModel;
        viewModel.CloseRequested += saved => CloseIfOpen(window, saved);
        await window.ShowDialog<bool>(_owner.RequireWindow());

        // A save can finish just as the window is closed with the title bar
        // button; the result, not the dialog button, decides success.
        return viewModel.Result is not null;
    }

    public async Task<bool> ShowContainerEditorAsync(ContainerEditorViewModel viewModel)
    {
        ContainerEditorWindow window = new();
        AttachProfileCatalog(window);
        window.DataContext = viewModel;
        viewModel.CloseRequested += saved => CloseIfOpen(window, saved);
        await window.ShowDialog<bool>(_owner.RequireWindow());
        return viewModel.Result is not null;
    }

    public async Task ShowTypeEditorAsync(TypeEditorViewModel viewModel)
    {
        TypeEditorWindow window = new();
        AttachProfileCatalog(window);
        window.DataContext = viewModel;
        viewModel.CloseRequested += () => CloseIfOpen(window, dialogResult: null);
        await window.ShowDialog(_owner.RequireWindow());
    }

    public async Task<ContainerDeleteMode?> ShowDeleteContainerAsync(DeleteContainerViewModel viewModel)
    {
        DeleteContainerWindow window = new() { DataContext = viewModel };
        viewModel.CloseRequested += () => CloseIfOpen(window, dialogResult: null);
        await window.ShowDialog(_owner.RequireWindow());
        return viewModel.Result;
    }

    public async Task<double?> ShowConsumeItemAsync(ConsumeItemViewModel viewModel)
    {
        ConsumeItemWindow window = new() { DataContext = viewModel };
        viewModel.CloseRequested += () => CloseIfOpen(window, dialogResult: null);
        await window.ShowDialog(_owner.RequireWindow());
        return viewModel.Result;
    }

    public async Task ShowAboutAsync(AboutViewModel viewModel)
    {
        AboutWindow window = new() { DataContext = viewModel };
        viewModel.CloseRequested += () => CloseIfOpen(window, dialogResult: null);
        await window.ShowDialog(_owner.RequireWindow());
    }

    public async Task ShowReportsAsync(ReportsViewModel viewModel)
    {
        ReportsWindow window = new() { DataContext = viewModel };
        viewModel.CloseRequested += () => CloseIfOpen(window, dialogResult: null);
        await window.ShowDialog(_owner.RequireWindow());
    }

    public async Task ShowMovementLogAsync(MovementLogViewModel viewModel)
    {
        MovementLogWindow window = new() { DataContext = viewModel };
        viewModel.CloseRequested += () => CloseIfOpen(window, dialogResult: null);
        await window.ShowDialog(_owner.RequireWindow());
    }

    public async Task ShowServerSettingsAsync(ServerSettingsViewModel viewModel)
    {
        ServerSettingsWindow window = new() { DataContext = viewModel };
        viewModel.CloseRequested += () => CloseIfOpen(window, dialogResult: null);
        await window.ShowDialog(_owner.RequireWindow());
    }

    public async Task ShowUsersAsync(UsersViewModel viewModel)
    {
        UsersWindow window = new() { DataContext = viewModel };
        viewModel.CloseRequested += () => CloseIfOpen(window, dialogResult: null);
        await window.ShowDialog(_owner.RequireWindow());
    }

    public async Task<string?> ShowChooseProfileAsync(ProfileSelectionViewModel viewModel)
    {
        ProfileSelectionWindow window = new() { DataContext = viewModel };
        viewModel.CloseRequested += () => CloseIfOpen(window, dialogResult: null);
        await window.ShowDialog(_owner.RequireWindow());
        return viewModel.Result;
    }

    public async Task<bool?> ShowExportOptionsAsync(ExportOptionsViewModel viewModel)
    {
        ExportOptionsWindow window = new() { DataContext = viewModel };
        viewModel.CloseRequested += () => CloseIfOpen(window, dialogResult: null);
        await window.ShowDialog(_owner.RequireWindow());
        return viewModel.Result;
    }

    private async Task ShowMessageCoreAsync(string title, string message)
    {
        await ShowPromptAsync(
            new PromptViewModel(title, message, "OK", showCancel: false),
            _owner.RequireWindow());
    }

    private static async Task<bool> ShowPromptAsync(PromptViewModel viewModel, Window owner)
    {
        PromptWindow window = new() { DataContext = viewModel };
        viewModel.CloseRequested += () => CloseIfOpen(window, dialogResult: null);
        await window.ShowDialog(owner);
        return viewModel.Result;
    }

    private void AttachProfileCatalog(Window window)
    {
        if (_iconGeometryCache is null)
        {
            return;
        }

        if (window.Resources.TryGetValue("TypeIconConverter", out object? typeResource) &&
            typeResource is TypeIconConverter typeConverter)
        {
            typeConverter.GeometryCache = _iconGeometryCache;
        }

        if (window.Resources.TryGetValue("IconKeyConverter", out object? iconResource) &&
            iconResource is IconKeyConverter iconConverter)
        {
            iconConverter.GeometryCache = _iconGeometryCache;
        }

        if (window.Resources.TryGetValue("PluralIconKeyConverter", out object? pluralResource) &&
            pluralResource is PluralIconKeyConverter pluralConverter)
        {
            pluralConverter.GeometryCache = _iconGeometryCache;
        }
    }

    private static void CloseIfOpen(Window window, object? dialogResult)
    {
        if (window.IsVisible)
        {
            window.Close(dialogResult);
        }
    }
}
