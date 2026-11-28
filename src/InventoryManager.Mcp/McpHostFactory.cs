using System.Reflection;
using InventoryManager.Core.Models;
using InventoryManager.Data.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace InventoryManager.Mcp;

/// <summary>Composition root for the headless MCP host.</summary>
public static class McpHostFactory
{
    /// <summary>The version reported to clients; matches the desktop app's format.</summary>
    public static string AppVersion { get; } =
        AppVersionReader.GetVersion(typeof(McpHostFactory).Assembly);

    public static IHost BuildHost(
        McpHostOptions options,
        Stream? inputStream = null,
        Stream? outputStream = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        if ((inputStream is null) != (outputStream is null))
        {
            throw new ArgumentException("Provide both streams or neither.");
        }

        // The host is built with no arguments on purpose. Anything an MCP client
        // passes to the process is parsed by McpCommandLine; handing it to the
        // host as well would let keys such as "--Logging:LogLevel:Default=Trace"
        // raise log verbosity, and configuration is not this server's input.
        HostApplicationBuilder builder = Host.CreateApplicationBuilder([]);

        // stdout belongs to the protocol. Every log line must go to stderr or it
        // corrupts the JSON-RPC stream.
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(console => console.LogToStandardErrorThreshold = LogLevel.Trace);

        // An explicit floor keeps routine diagnostics off the stream altogether:
        // warnings and errors are the only lines worth paying for in a server that
        // answers over stdio.
        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        builder.Services.AddInventoryManagerData(AppVersion);
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton<ToolExecutor>();

        IMcpServerBuilder mcp = builder.Services
            .AddMcpServer(server =>
            {
                server.ServerInfo = new Implementation
                {
                    Name = "Inventory Manager",
                    Version = AppVersion,
                };

                server.ServerInstructions =
                    "This server exposes one local household inventory: a tree of containers and items, " +
                    "their types and configurable fields, and JSON Lines transfer. " +
                    "Use list_container_choices to find ids; Root is never a valid parent. " +
                    "Dates are ISO yyyy-MM-dd; ids are GUIDs. " +
                    "Read tools are safe. Write tools validate through the application's services. " +
                    "Destructive tools require confirm=true; review get_subtree_summary first and prefer " +
                    "mode=reparentChildren over deleteContents. " +
                    "The server may be read-only, in which case every mutating tool fails with code read_only.";
            });

        if (inputStream is null)
        {
            mcp.WithStdioServerTransport();
        }
        else
        {
            // Tests use in-memory pipes; production always uses stdio.
            mcp.WithStreamServerTransport(inputStream, outputStream!);
        }

        mcp.WithToolsFromAssembly(Assembly.GetExecutingAssembly(), ToolJson.Options);

        return builder.Build();
    }
}
