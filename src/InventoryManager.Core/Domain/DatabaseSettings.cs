namespace InventoryManager.Core.Domain;

/// <summary>
/// Per-database configuration stored as a single row (<c>Id = 1</c>).
/// Currently holds the database's default inventory profile key; application
/// preferences such as theme and zoom remain in local settings, never here.
/// </summary>
public sealed class DatabaseSettings
{
    public const int SingletonId = 1;

    public const int MaxProfileKeyLength = 64;

    public int Id { get; set; } = SingletonId;

    public string DefaultProfileKey { get; set; } = BuiltInTypes.DefaultProfileKey;

    public DateTimeOffset UpdatedAt { get; set; }
}
