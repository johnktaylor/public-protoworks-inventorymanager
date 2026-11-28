using InventoryManager.Core.Models;

namespace InventoryManager.Server;

/// <summary>
/// A snapshot of the embedded web server. <see cref="Urls"/> lists the addresses
/// Kestrel is actually listening on; <see cref="LastError"/> explains the most
/// recent start or stop failure and is cleared by a successful start or a clean
/// stop. <see cref="Settings"/> is the configuration the running server uses, so
/// a caller can confirm that an apply reached the requested state.
/// </summary>
public sealed record ServerStatus(
    bool IsRunning,
    IReadOnlyList<string> Urls,
    string? LastError,
    string? DatabasePath = null,
    ServerSettings? Settings = null)
{
    public static ServerStatus Stopped { get; } = new(false, [], null);
}
