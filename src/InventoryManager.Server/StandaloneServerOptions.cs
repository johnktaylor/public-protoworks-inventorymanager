using System.Net;
using InventoryManager.Core.Models;

namespace InventoryManager.Server;

/// <summary>
/// Runtime configuration for hosting <see cref="StandaloneWebServer"/> outside
/// the desktop application.
/// </summary>
public sealed record StandaloneServerOptions(
    IPAddress BindAddress,
    int Port = ServerSettings.DefaultPort,
    bool UseHttps = false,
    string? CertificatePath = null,
    ProxyTrustOptions? ProxyTrust = null)
{
    public static StandaloneServerOptions Default { get; } = new(IPAddress.Loopback);
}
