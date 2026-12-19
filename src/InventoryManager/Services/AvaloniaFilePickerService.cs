using Avalonia.Platform.Storage;

namespace InventoryManager.Services;

/// <summary>
/// Storage-provider file pickers with the documented filters. Only local paths
/// are accepted because the workspace and transfer services work with files.
/// </summary>
public sealed class AvaloniaFilePickerService : IFilePickerService
{
    private static readonly FilePickerFileType _databaseFiles = new("Inventory databases")
    {
        Patterns = ["*.db", "*.sqlite", "*.sqlite3"],
    };

    private static readonly FilePickerFileType _jsonLinesFiles = new("JSON Lines")
    {
        Patterns = ["*.jsonl"],
    };

    private static readonly FilePickerFileType _pdfFiles = new("PDF documents")
    {
        Patterns = ["*.pdf"],
    };

    private static readonly FilePickerFileType _certificateFiles = new("PFX certificates")
    {
        Patterns = ["*.pfx", "*.p12"],
    };

    private static readonly FilePickerFileType _anyFile = new("All files")
    {
        Patterns = ["*"],
    };

    private readonly WindowOwner _owner;

    public AvaloniaFilePickerService(WindowOwner owner)
    {
        _owner = owner;
    }

    public Task<string?> PickOpenDatabaseAsync() =>
        PickOpenAsync("Open inventory database", _databaseFiles);

    public Task<string?> PickOpenDatabaseForImportAsync() =>
        PickOpenAsync("Import inventory database", _databaseFiles);

    public Task<string?> PickOpenJsonLinesAsync() =>
        PickOpenAsync("Import JSON Lines", _jsonLinesFiles);

    public Task<string?> PickSaveDatabaseAsync(string suggestedFileName) =>
        PickSaveAsync("Create inventory database", suggestedFileName, "db", _databaseFiles, showOverwritePrompt: false);

    public Task<string?> PickSaveDatabaseBackupAsync(string suggestedFileName) =>
        PickSaveAsync("Back up inventory database", suggestedFileName, "db", _databaseFiles, showOverwritePrompt: true);

    public Task<string?> PickSaveJsonLinesAsync(string suggestedFileName) =>
        PickSaveAsync("Export JSON Lines", suggestedFileName, "jsonl", _jsonLinesFiles, showOverwritePrompt: true);

    public Task<string?> PickAttachmentAsync() =>
        PickOpenAsync("Add attachment", _anyFile);

    public Task<string?> PickSaveReportAsync(string suggestedFileName) =>
        PickSaveAsync("Export report", suggestedFileName, "pdf", _pdfFiles, showOverwritePrompt: true);

    public Task<string?> PickCertificateAsync() =>
        PickOpenAsync("Choose HTTPS certificate", _certificateFiles);

    public async Task<string?> PickAttachmentSaveTargetAsync(string suggestedFileName)
    {
        IStorageFile? file = await _owner.RequireWindow().StorageProvider.SaveFilePickerAsync(
            new FilePickerSaveOptions
            {
                Title = "Save attachment as",
                SuggestedFileName = suggestedFileName,
                ShowOverwritePrompt = true,
                FileTypeChoices = [_anyFile],
            });

        return file is null ? null : ToLocalPath(file);
    }

    private async Task<string?> PickOpenAsync(string title, FilePickerFileType filter)
    {
        IReadOnlyList<IStorageFile> files = await _owner.RequireWindow().StorageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                FileTypeFilter = [filter],
            });

        return files.Count == 0 ? null : ToLocalPath(files[0]);
    }

    private async Task<string?> PickSaveAsync(
        string title,
        string suggestedFileName,
        string extension,
        FilePickerFileType filter,
        bool showOverwritePrompt)
    {
        IStorageFile? file = await _owner.RequireWindow().StorageProvider.SaveFilePickerAsync(
            new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = suggestedFileName,
                DefaultExtension = extension,
                ShowOverwritePrompt = showOverwritePrompt,
                FileTypeChoices = [filter],
            });

        return file is null ? null : EnsureExtension(ToLocalPath(file), extension);
    }

    private static string ToLocalPath(IStorageFile file) =>
        file.TryGetLocalPath()
        ?? throw new InvalidOperationException("Only local files are supported.");

    private static string EnsureExtension(string path, string extension) =>
        Path.HasExtension(path) ? path : $"{path}.{extension}";
}
