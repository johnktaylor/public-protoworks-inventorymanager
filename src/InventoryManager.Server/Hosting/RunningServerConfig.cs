using System.Net;
using InventoryManager.Core.Models;

namespace InventoryManager.Server.Hosting;

/// <summary>
/// Normalized runtime binding and proxy configuration for a single
/// <see cref="RunningServer"/> instance.
/// </summary>
internal sealed record RunningServerConfig(
    IPAddress BindAddress,
    int Port,
    bool UseHttps,
    string? CertificatePath,
    ProxyTrustOptions? ProxyTrust = null,
    ServerSettings? SourceSettings = null)
{
    public static RunningServerConfig FromDesktopSettings(ServerSettings settings) =>
        new(
            IPAddress.Parse(settings.BindAddress),
            settings.Port,
            settings.UseHttps,
            settings.CertificatePath,
            ProxyTrust: null,
            SourceSettings: settings);
}
