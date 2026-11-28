using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.ViewModels;

namespace InventoryManager.Services;

/// <summary>
/// Opens the feature dialogs. View models are created by the caller so the
/// dialog layer stays purely presentational and easy to fake.
/// </summary>
public interface IDialogService
{
    Task<bool> ShowItemEditorAsync(ItemEditorViewModel viewModel);

    Task<bool> ShowContainerEditorAsync(ContainerEditorViewModel viewModel);

    Task ShowTypeEditorAsync(TypeEditorViewModel viewModel);

    Task<ContainerDeleteMode?> ShowDeleteContainerAsync(DeleteContainerViewModel viewModel);

    /// <summary>
    /// Shows the consume prompt. Returns the quantity to consume, or null when the
    /// user cancels.
    /// </summary>
    Task<double?> ShowConsumeItemAsync(ConsumeItemViewModel viewModel);

    Task ShowAboutAsync(AboutViewModel viewModel);

    Task ShowReportsAsync(ReportsViewModel viewModel);

    Task ShowMovementLogAsync(MovementLogViewModel viewModel);

    Task ShowServerSettingsAsync(ServerSettingsViewModel viewModel);

    Task ShowUsersAsync(UsersViewModel viewModel);

    Task<string?> ShowChooseProfileAsync(ProfileSelectionViewModel viewModel) =>
        Task.FromResult<string?>(viewModel.SelectedProfile?.Key ?? BuiltInTypes.DefaultProfileKey);

    /// <summary>
    /// Shows the JSON Lines export options dialog. Returns whether to include
    /// attachments, or null when the user cancels.
    /// </summary>
    Task<bool?> ShowExportOptionsAsync(ExportOptionsViewModel viewModel) =>
        Task.FromResult<bool?>(viewModel.IncludeAttachments);
}
