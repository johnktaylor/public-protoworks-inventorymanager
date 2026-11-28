using InventoryManager.Core.Models;
using InventoryManager.Mcp;
using InventoryManager.Web;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Application version resolution across the desktop, standalone web, and MCP
/// assemblies and fallback formatting rules.
/// </summary>
public sealed class AppVersionReaderTests
{
    private const string ExpectedCurrentVersion = "V1.0a";

    [Fact]
    public void HostAssemblies_ReportTheConfiguredCodebaseVersion()
    {
        Assert.Equal(ExpectedCurrentVersion, AppVersionReader.GetVersion(typeof(App).Assembly));
        Assert.Equal(ExpectedCurrentVersion, WebHostRunner.AppVersion);
        Assert.Equal(ExpectedCurrentVersion, McpHostFactory.AppVersion);
    }

    [Theory]
    [InlineData("V1.0a", "1.0.0.0", "V1.0a")]
    [InlineData("V1.0a+abcdef1234", "1.0.0.0", "V1.0a")]
    [InlineData("  V1.0a  ", "1.0.0.0", "V1.0a")]
    [InlineData(null, "1.2.3.4", "1.2.3")]
    [InlineData("   ", "1.2.3.4", "1.2.3")]
    [InlineData("+metadata-only", "2.3.4.0", "2.3.4")]
    [InlineData(null, null, "0.0.0")]
    public void FormatVersion_PrefersInformationalVersion_StripsBuildMetadata_AndFallsBackCleanly(
        string? informationalVersion,
        string? assemblyVersion,
        string expected)
    {
        Version? parsed = assemblyVersion is null ? null : Version.Parse(assemblyVersion);

        string actual = AppVersionReader.FormatVersion(informationalVersion, parsed);

        Assert.Equal(expected, actual);
    }
}
