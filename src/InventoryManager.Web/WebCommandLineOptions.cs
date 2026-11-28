using System.Net;
using InventoryManager.Core.Models;
using InventoryManager.Server;

namespace InventoryManager.Web;

internal sealed record WebCommandLineOptions(
    WebCommandKind Command,
    string? DatabasePath = null,
    IPAddress? BindAddress = null,
    int Port = ServerSettings.DefaultPort,
    bool UseHttps = false,
    string? CertificatePath = null,
    ProxyTrustOptions? ProxyTrust = null,
    string? UserName = null,
    string? NewUserName = null,
    bool PasswordFromStdIn = false)
{
    public StandaloneServerOptions ToStandaloneServerOptions() =>
        new(
            BindAddress ?? IPAddress.Loopback,
            Port,
            UseHttps,
            CertificatePath,
            ProxyTrust);
}
