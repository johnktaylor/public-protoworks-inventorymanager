namespace InventoryManager.Core.Models;

/// <summary>Result of backing up the active database to a user-chosen file.</summary>
public sealed record DatabaseBackupResult(string DestinationPath, long BytesWritten);
