namespace InventoryManager.Data.Infrastructure;

/// <summary>
/// Legacy Pantry Manager application-data locations. These names exist only for
/// the one-time migration and must not be used for new files.
/// </summary>
public static class LegacyPantryPaths
{
    public const string RootFolderName = "PantryManager";
    public const string DefaultDatabaseFileName = "pantry.db";
    public const string DefaultDatabaseWalFileName = "pantry.db-wal";
    public const string DefaultDatabaseShmFileName = "pantry.db-shm";
    public const string DefaultDatabaseJournalFileName = "pantry.db-journal";

    public static string Root => Path.Combine(LocalApplicationData, RootFolderName);

    private static string LocalApplicationData =>
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
}
