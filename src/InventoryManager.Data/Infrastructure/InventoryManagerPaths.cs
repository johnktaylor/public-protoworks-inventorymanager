namespace InventoryManager.Data.Infrastructure;

/// <summary>
/// The single source of truth for Inventory Manager's application-data paths.
/// </summary>
public static class InventoryManagerPaths
{
    public const string RootFolderName = "InventoryManager";
    public const string SettingsFileName = "settings.json";
    public const string DefaultDatabaseFileName = "inventory.db";
    public const string ProfilesFolderName = "profiles";

    public static string Root => Path.Combine(LocalApplicationData, RootFolderName);

    public static string SettingsPath => Path.Combine(Root, SettingsFileName);

    public static string DefaultDatabasePath => Path.Combine(Root, DefaultDatabaseFileName);

    public static string ProfilesDirectory => Path.Combine(Root, ProfilesFolderName);

    private static string LocalApplicationData =>
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
}
