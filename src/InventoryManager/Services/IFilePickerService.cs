namespace InventoryManager.Services;

/// <summary>
/// File pickers behind a string-path interface, so view models never see
/// Avalonia storage types. A null result means the user cancelled.
/// </summary>
public interface IFilePickerService
{
    Task<string?> PickOpenDatabaseAsync();

    Task<string?> PickSaveDatabaseAsync(string suggestedFileName);

    /// <summary>Picks where to save a backup copy of the active database.</summary>
    Task<string?> PickSaveDatabaseBackupAsync(string suggestedFileName);

    Task<string?> PickOpenJsonLinesAsync();

    Task<string?> PickSaveJsonLinesAsync(string suggestedFileName);

    Task<string?> PickOpenDatabaseForImportAsync();

    /// <summary>Picks a file to attach to a container. Any file type is offered.</summary>
    Task<string?> PickAttachmentAsync();

    /// <summary>Picks where to save a copy of an attachment.</summary>
    Task<string?> PickAttachmentSaveTargetAsync(string suggestedFileName);

    /// <summary>Picks where to write a report PDF.</summary>
    Task<string?> PickSaveReportAsync(string suggestedFileName);

    /// <summary>Picks the PFX certificate used by the embedded web server.</summary>
    Task<string?> PickCertificateAsync();
}
