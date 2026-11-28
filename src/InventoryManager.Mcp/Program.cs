using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace InventoryManager.Mcp;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        McpCommandLineOptions commandLine;
        try
        {
            commandLine = McpCommandLine.Parse(args);
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or IOException)
        {
            await WriteErrorAsync(exception.Message);
            return 2;
        }

        if (commandLine.ShowHelp)
        {
            await WriteErrorAsync(McpCommandLine.HelpText);
            return 0;
        }

        IInventoryWorkspace? workspace = null;

        try
        {
            // Composition failures happen before the client can see tool results,
            // so they must be reported through the same single stderr line.
            using IHost host = McpHostFactory.BuildHost(
                new McpHostOptions(commandLine.ReadOnly));

            workspace = host.Services.GetRequiredService<IInventoryWorkspace>();

            string databasePath = commandLine.DatabasePath ?? await ResolveDatabasePathAsync(host);
            await workspace.OpenAsync(
                databasePath,
                remember: false,
                readOnly: commandLine.ReadOnly);

            await host.RunAsync();
            return 0;
        }
        catch (Exception exception)
        {
            // Startup failures happen before the client can see tool results, so
            // stderr is the only channel that can explain them.
            await WriteErrorAsync("Inventory Manager MCP: " + exception.Message);
            return 1;
        }
        finally
        {
            if (workspace is not null)
            {
                await workspace.CloseAsync();
            }
        }
    }

    /// <summary>
    /// Writes a startup message to stderr. A closed or redirected stderr must not
    /// turn an orderly exit into an unhandled exception.
    /// </summary>
    private static async Task WriteErrorAsync(string message)
    {
        try
        {
            await Console.Error.WriteLineAsync(message);
        }
        catch (IOException)
        {
            // No channel left; the exit code still reports the outcome.
        }
    }

    private static async Task<string> ResolveDatabasePathAsync(IHost host)
    {
        IWorkspaceSettingsStore settingsStore = host.Services.GetRequiredService<IWorkspaceSettingsStore>();
        WorkspaceSettings settings = await settingsStore.LoadAsync();

        if (string.IsNullOrWhiteSpace(settings.LastDatabasePath))
        {
            throw new InventoryFileException(
                "No database was specified. Pass --database <path>, or open a database in the desktop app first.");
        }

        return settings.LastDatabasePath;
    }
}
