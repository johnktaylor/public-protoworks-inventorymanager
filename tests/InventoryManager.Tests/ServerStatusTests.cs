using InventoryManager.Core.Models;
using InventoryManager.Server;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The status snapshot carries the configuration the running server actually
/// uses, so a caller can distinguish a matching server from a stale one.
/// </summary>
public sealed class ServerStatusTests
{
    [Fact]
    public void Settings_DistinguishMatchingFromChangedConfiguration()
    {
        ServerSettings settings = new(
            Enabled: true,
            BindAddress: ServerSettings.LoopbackAddress,
            Port: 5180,
            UseHttps: false,
            CertificatePath: null);
        ServerStatus status = new(
            IsRunning: true,
            Urls: ["http://127.0.0.1:5180"],
            LastError: null,
            DatabasePath: "/data/inventory.db",
            Settings: settings);

        Assert.Equal(status, status with { });
        Assert.Equal(settings, status.Settings);

        Assert.NotEqual(status, status with { Settings = settings with { BindAddress = ServerSettings.AnyAddress } });
        Assert.NotEqual(status, status with { Settings = settings with { Port = 5181 } });
        Assert.NotEqual(status, status with { Settings = settings with { UseHttps = true } });
        Assert.NotEqual(status, status with { DatabasePath = "/data/other.db" });
    }
}
