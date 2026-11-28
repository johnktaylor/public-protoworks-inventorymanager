using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Data.Infrastructure;
using InventoryManager.Data.Transfer;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Data.Services;

/// <summary>
/// Merges an exported JSON Lines snapshot or another Inventory Manager database
/// into the active database. The source is validated completely before the
/// target is backed up and written; any failure rolls the target back.
/// </summary>
public sealed class InventoryImportService : IInventoryImportService
{
    private readonly IDbContextFactory<InventoryDbContext> _contextFactory;
    private readonly InventoryDatabaseLocator _locator;
    private readonly TimeProvider _timeProvider;
    private readonly ImportExportOptions _options;
    private readonly IInventoryProfileCatalog _profileCatalog;

    public InventoryImportService(
        IDbContextFactory<InventoryDbContext> contextFactory,
        InventoryDatabaseLocator locator,
        TimeProvider timeProvider,
        ImportExportOptions options,
        IInventoryProfileCatalog? profileCatalog = null)
    {
        _contextFactory = contextFactory;
        _locator = locator;
        _timeProvider = timeProvider;
        _options = options;
        _profileCatalog = profileCatalog ?? InventoryProfileCatalog.BuiltIn;
    }

    public async Task<ImportResult> ImportJsonLinesAsync(
        string sourcePath,
        CancellationToken cancellationToken = default)
    {
        ImportDocument document = await JsonLinesReader.ReadAsync(
            sourcePath,
            _options.Limits,
            cancellationToken);

        return await ImportAsync(document, cancellationToken);
    }

    public async Task<ImportResult> ImportDatabaseAsync(
        string sourcePath,
        CancellationToken cancellationToken = default)
    {
        string targetPath = GetTargetPath();
        string fullSourcePath = Path.GetFullPath(sourcePath);

        if (PathIdentity.IsSameFile(fullSourcePath, targetPath))
        {
            throw new ImportException("The source and target databases are the same file.");
        }

        ImportDocument document = await ExternalDatabaseReader.ReadAsync(
            fullSourcePath,
            _timeProvider,
            _options,
            cancellationToken);

        return await ImportAsync(document, cancellationToken);
    }

    private async Task<ImportResult> ImportAsync(ImportDocument document, CancellationToken cancellationToken)
    {
        // Fail before validating a large source when no database is open.
        string targetPath = GetTargetPath();

        ImportValidator.Validate(document, _options.Limits, _profileCatalog);

        if (document.DataRecordCount == 0)
        {
            return new ImportResult(0, 0, 0, 0, 0, 0);
        }

        await DatabaseBackup.CopyAsync(targetPath, cancellationToken);

        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        ImportResult result = await new ImportWriter(context, _profileCatalog)
            .WriteAsync(document, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private string GetTargetPath() =>
        _locator.DatabasePath
        ?? throw new InvalidOperationException("Open an inventory database before importing.");
}
