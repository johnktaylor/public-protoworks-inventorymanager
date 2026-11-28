using InventoryManager.Core.Domain;

namespace InventoryManager.Mcp;

/// <summary>What is being served and which schema the file has.</summary>
/// <remarks>
/// Only the file name is reported. The absolute path is the user's private
/// location and a client never needs it.
/// </remarks>
public sealed record WorkspaceInfo(
    string DatabaseFileName,
    bool ReadOnly,
    string AppVersion,
    IReadOnlyList<string> AppliedMigrations,
    string DefaultProfileKey = BuiltInTypes.DefaultProfileKey);
