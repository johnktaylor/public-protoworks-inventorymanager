using InventoryManager.Mcp;
using Xunit;

namespace InventoryManager.Tests;

public sealed class McpCommandLineTests
{
    [Fact]
    public void Parse_AcceptsADatabasePathAndReadOnly()
    {
        McpCommandLineOptions options = McpCommandLine.Parse(
            ["--database", @"C:\inventory\inventory.db", "--read-only"]);

        Assert.Equal(Path.GetFullPath(@"C:\inventory\inventory.db"), options.DatabasePath);
        Assert.True(options.ReadOnly);
        Assert.False(options.ShowHelp);
    }

    [Fact]
    public void Parse_AcceptsTheInlineDatabaseForm()
    {
        McpCommandLineOptions options = McpCommandLine.Parse(["--database=./relative.db"]);

        Assert.Equal(Path.GetFullPath("./relative.db"), options.DatabasePath);
    }

    [Fact]
    public void Parse_RejectsAnOptionWhereTheDatabasePathBelongs()
    {
        Assert.Throws<ArgumentException>(() => McpCommandLine.Parse(["--database", "--read-only"]));
        Assert.Throws<ArgumentException>(() => McpCommandLine.Parse(["--database=--read-only"]));
    }

    [Fact]
    public void Parse_RejectsAnUnknownArgument()
    {
        Assert.Throws<ArgumentException>(() => McpCommandLine.Parse(["--nonsense"]));
    }
}
