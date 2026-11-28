using InventoryManager.Core.Models;

namespace InventoryManager.ViewModels;

/// <summary>The two supported bind addresses: loopback and every interface.</summary>
public static class ServerBindCatalog
{
    public static ServerBindChoice Loopback { get; } =
        new(ServerSettings.LoopbackAddress, "This computer only (127.0.0.1)");

    public static ServerBindChoice Lan { get; } =
        new(ServerSettings.AnyAddress, "This network (0.0.0.0)");

    public static IReadOnlyList<ServerBindChoice> All { get; } = [Loopback, Lan];

    public static ServerBindChoice For(string? address) =>
        string.Equals(address, ServerSettings.AnyAddress, StringComparison.Ordinal)
            ? Lan
            : Loopback;
}
