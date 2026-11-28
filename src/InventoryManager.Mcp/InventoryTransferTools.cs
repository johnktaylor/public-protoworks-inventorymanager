using System.ComponentModel;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Models;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace InventoryManager.Mcp;

/// <summary>JSON Lines export and merge-only import tools.</summary>
[McpServerToolType]
public sealed class InventoryTransferTools
{
    private readonly IInventoryExportService _exporter;
    private readonly IInventoryImportService _importer;
    private readonly IInventoryWorkspace _workspace;
    private readonly ToolExecutor _executor;

    public InventoryTransferTools(
        IInventoryExportService exporter,
        IInventoryImportService importer,
        IInventoryWorkspace workspace,
        ToolExecutor executor)
    {
        _exporter = exporter;
        _importer = importer;
        _workspace = workspace;
        _executor = executor;
    }

    [McpServerTool(Name = "export_jsonl", Destructive = false, Idempotent = true)]
    [Description("Write the active database as a JSON Lines snapshot to a .jsonl file. Export is read-only " +
                 "for the inventory and writes the file atomically. An existing file is replaced only with " +
                 "overwrite=true. It is allowed with --read-only. Attachment items and their bytes are left " +
                 "out unless includeAttachments=true and confirm=true are both set.")]
    public Task<CallToolResult> ExportJsonLinesAsync(
        [Description("Destination file path. It must end in .jsonl and must not be the active database, " +
                     "one of its sidecars, a backup of it, or the application settings file.")]
        string destinationPath,
        [Description("Set true to replace a file that already exists at the destination.")]
        bool overwrite = false,
        [Description("Set true to include Attachment items and their file bytes. Requires confirm=true " +
                     "because it copies attachment data out of the database.")]
        bool includeAttachments = false,
        [Description("Must be true when includeAttachments is true.")]
        bool confirm = false,
        CancellationToken cancellationToken = default) =>
        _executor.ExportAsync(
            async token =>
            {
                string activePath = _workspace.CurrentDatabasePath
                    ?? throw new ToolFailureException(
                        ToolErrorCodes.InvalidRequest,
                        "Open an inventory database before exporting.");

                if (includeAttachments)
                {
                    RequireConfirmation(confirm, "including attachment bytes in the export");

                    // Read-only mode exists so nothing leaves the database. A
                    // JSON Lines export without attachment bytes is still allowed.
                    if (_executor.IsReadOnly)
                    {
                        throw new ToolFailureException(
                            ToolErrorCodes.ReadOnly,
                            "This server was started with --read-only, so attachment bytes cannot be " +
                            "exported. Export without includeAttachments to write a metadata-only snapshot.");
                    }
                }

                string fullPath = TransferPathGuard.RequireExportDestination(
                    destinationPath,
                    overwrite);

                WorkspaceSettings settings = await _workspace.GetSettingsAsync(token);

                return await _exporter.ExportJsonLinesAsync(
                    fullPath,
                    knownDatabasePaths: settings.RecentDatabases,
                    includeAttachments: includeAttachments,
                    overwrite: overwrite,
                    cancellationToken: token);
            },
            cancellationToken);

    [McpServerTool(Name = "import_jsonl", Destructive = true, Idempotent = false)]
    [Description("Merge a JSON Lines snapshot into the active database. The target is backed up first and " +
                 "the import runs in one transaction. Imported content is re-homed under the target's " +
                 "Unallocated container. Requires confirm=true.")]
    public Task<CallToolResult> ImportJsonLinesAsync(
        [Description("The .jsonl file to import. It must be an existing regular file.")] string sourcePath,
        [Description("Must be true. The target database is backed up before anything is written.")]
        bool confirm,
        CancellationToken cancellationToken) =>
        _executor.ImportAsync(async token =>
        {
            RequireConfirmation(confirm, "importing a JSON Lines file");
            string fullPath = TransferPathGuard.RequireJsonLinesSource(sourcePath);
            return await _importer.ImportJsonLinesAsync(fullPath, token);
        }, cancellationToken);

    [McpServerTool(Name = "import_database", Destructive = true, Idempotent = false)]
    [Description("Merge another Inventory Manager database into the active database. The source is opened " +
                 "read-only and never modified; the target is backed up first and the import runs in one " +
                 "transaction. Requires confirm=true.")]
    public Task<CallToolResult> ImportDatabaseAsync(
        [Description("The Inventory Manager SQLite file (.db, .sqlite, .sqlite3) to import.")]
        string sourcePath,
        [Description("Must be true. The target database is backed up before anything is written.")]
        bool confirm,
        CancellationToken cancellationToken) =>
        _executor.ImportAsync(async token =>
        {
            RequireConfirmation(confirm, "importing another database");
            string fullPath = TransferPathGuard.RequireDatabaseSource(sourcePath);
            return await _importer.ImportDatabaseAsync(fullPath, token);
        }, cancellationToken);

    private static void RequireConfirmation(bool confirm, string action)
    {
        if (!confirm)
        {
            throw new ToolFailureException(
                ToolErrorCodes.ConfirmationRequired,
                $"Set confirm=true to approve {action}.");
        }
    }
}
