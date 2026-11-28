using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Serialization;
using InventoryManager.Core.Abstractions;
using InventoryManager.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace InventoryManager.Tests.Support;

/// <summary>
/// Runs the real MCP host over in-memory pipes and connects a real client, so
/// tests exercise tool discovery, argument binding, and result shapes rather
/// than calling tool methods directly.
/// </summary>
public sealed class McpTestHost : IAsyncDisposable
{
    private readonly IHost _host;
    private readonly IInventoryWorkspace _workspace;
    private readonly Pipe _clientToServer;
    private readonly Pipe _serverToClient;

    private McpTestHost(
        IHost host,
        IInventoryWorkspace workspace,
        McpClient client,
        Pipe clientToServer,
        Pipe serverToClient)
    {
        _host = host;
        _workspace = workspace;
        Client = client;
        _clientToServer = clientToServer;
        _serverToClient = serverToClient;
    }

    public McpClient Client { get; }

    public IServiceProvider Services => _host.Services;

    public static async Task<McpTestHost> CreateAsync(TestDatabase database, bool readOnly = false)
    {
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        IHost host = McpHostFactory.BuildHost(
            new McpHostOptions(readOnly),
            clientToServer.Reader.AsStream(),
            serverToClient.Writer.AsStream());

        IInventoryWorkspace workspace = host.Services.GetRequiredService<IInventoryWorkspace>();
        await workspace.OpenAsync(database.DatabasePath, remember: false, readOnly: readOnly);
        await host.StartAsync();

        var transport = new StreamClientTransport(
            clientToServer.Writer.AsStream(),
            serverToClient.Reader.AsStream());

        McpClient client = await McpClient.CreateAsync(transport);

        return new McpTestHost(host, workspace, client, clientToServer, serverToClient);
    }

    public async Task<CallToolResult> CallAsync(
        string toolName,
        IReadOnlyDictionary<string, object?>? arguments = null,
        CancellationToken cancellationToken = default) =>
        await Client.CallToolAsync(toolName, arguments, cancellationToken: cancellationToken);

    private static readonly JsonSerializerOptions _readOptions = CreateReadOptions();

    public static string Text(CallToolResult result) =>
        result.Content.OfType<TextContentBlock>().Single().Text;

    public static T Read<T>(CallToolResult result) =>
        JsonSerializer.Deserialize<T>(Text(result), _readOptions)
        ?? throw new InvalidOperationException("The tool returned no JSON body.");

    public static ToolError ReadError(CallToolResult result) => Read<ToolError>(result);

    private static JsonSerializerOptions CreateReadOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();

        // Close the database before the host disposes the services that own it.
        await _workspace.CloseAsync();
        await _host.StopAsync();
        _host.Dispose();
        _clientToServer.Writer.Complete();
        _serverToClient.Reader.Complete();
    }
}
