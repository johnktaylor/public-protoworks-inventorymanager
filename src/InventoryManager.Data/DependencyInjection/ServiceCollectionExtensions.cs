using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Security;
using InventoryManager.Data.Infrastructure;
using InventoryManager.Data.Services;
using InventoryManager.Data.Settings;
using InventoryManager.Data.Transfer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace InventoryManager.Data.DependencyInjection;

/// <summary>Composition root registration for the data and application services.</summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddInventoryManagerData(
        this IServiceCollection services,
        string appVersion = "0.0.0")
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IPasswordHasher, PasswordHasherService>();
        services.TryAddSingleton<IInventoryProfileCatalog>(
            _ => InventoryProfileCatalog.Create(InventoryManagerPaths.ProfilesDirectory));
        services.AddSingleton(new ImportExportOptions(appVersion, ImportLimits.Default));
        services.AddSingleton<InventoryDatabaseLocator>();
        services.AddSingleton<IDbContextFactory<InventoryDbContext>, InventoryDbContextFactory>();
        services.AddSingleton<IWorkspaceSettingsStore, JsonWorkspaceSettingsStore>();
        services.AddSingleton<IApplicationDataMigrator, ApplicationDataMigrator>();
        services.AddSingleton<DatabaseInitializer>();
        services.AddSingleton<IInventoryWorkspace, InventoryWorkspace>();

        services.AddTransient<ITreeQueryService, TreeQueryService>();
        services.AddTransient<IInventoryService, InventoryService>();
        services.AddTransient<IInventoryTypeService, InventoryTypeService>();
        services.AddTransient<IDatabaseProfileService, DatabaseProfileService>();
        services.AddTransient<IVirtualGroupingService, VirtualGroupingService>();
        services.AddTransient<IItemSortService, ItemSortService>();
        services.AddTransient<IItemAttachmentService, ItemAttachmentService>();
        services.AddTransient<IInventoryExportService, JsonLinesExportService>();
        services.AddTransient<IInventoryImportService, InventoryImportService>();
        services.AddTransient<IDatabaseBackupService, DatabaseBackupService>();
        services.AddTransient<IInventoryReportService, InventoryReportService>();
        services.AddTransient<IMovementLogService, MovementLogService>();
        services.AddTransient<IAppUserService, AppUserService>();

        return services;
    }
}
