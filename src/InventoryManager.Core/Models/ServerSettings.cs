namespace InventoryManager.Core.Models;

/// <summary>
/// The embedded web server's persisted configuration. It lives in application
/// settings, never in an inventory database, so it is not exported or imported.
/// </summary>
/// <remarks>
/// <see cref="CertificatePath"/> names a user-supplied PFX file. Its password is
/// never stored here; it is read from the
/// <c>INVENTORYMANAGER_CERT_PASSWORD</c> environment variable when the server
/// starts.
/// </remarks>
public sealed record ServerSettings(
    bool Enabled = false,
    string BindAddress = ServerSettings.LoopbackAddress,
    int Port = ServerSettings.DefaultPort,
    bool UseHttps = false,
    string? CertificatePath = null)
{
    /// <summary>Only this machine can reach the server.</summary>
    public const string LoopbackAddress = "127.0.0.1";

    /// <summary>Every interface, so a LAN client can reach the server.</summary>
    public const string AnyAddress = "0.0.0.0";

    public const int DefaultPort = 5180;

    public static ServerSettings Default { get; } = new();

    /// <summary>
    /// Returns a value that is safe to persist and start with: an unknown bind
    /// address becomes loopback, an out-of-range port becomes the default, and a
    /// blank certificate path becomes null. It never enables the server.
    /// </summary>
    public static ServerSettings Normalize(ServerSettings? settings)
    {
        if (settings is null)
        {
            return Default;
        }

        string bindAddress = settings.BindAddress == AnyAddress
            ? AnyAddress
            : LoopbackAddress;
        int port = settings.Port is >= 1 and <= 65535
            ? settings.Port
            : DefaultPort;
        string? certificatePath = string.IsNullOrWhiteSpace(settings.CertificatePath)
            ? null
            : settings.CertificatePath.Trim();

        return new ServerSettings(
            settings.Enabled,
            bindAddress,
            port,
            settings.UseHttps,
            certificatePath);
    }
}
