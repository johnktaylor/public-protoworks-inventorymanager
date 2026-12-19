using System.Globalization;
using System.Net;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Data.DependencyInjection;
using InventoryManager.Server;
using Microsoft.Extensions.DependencyInjection;

namespace InventoryManager.Web;

/// <summary>
/// Composition root and command dispatcher for the standalone web server and
/// its user-management CLI.
/// </summary>
internal static class WebHostRunner
{
    public static string AppVersion { get; } =
        AppVersionReader.GetVersion(typeof(WebHostRunner).Assembly);

    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextReader input,
        TextWriter output,
        TextWriter error,
        bool isInputRedirected,
        TimeProvider? clock = null,
        IWorkspaceSettingsStore? settingsStoreOverride = null,
        Func<string>? interactivePasswordRead = null,
        Action<StandaloneWebServer>? onServerStarted = null,
        CancellationToken cancellationToken = default)
    {
        WebCommandLineOptions options;
        try
        {
            options = WebCommandLine.Parse(args);
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or IOException)
        {
            await WriteLineSafeAsync(error, exception.Message);
            return 2;
        }

        if (options.Command == WebCommandKind.Help)
        {
            await WriteLineSafeAsync(output, WebCommandLine.HelpText);
            return 0;
        }

        ServiceCollection services = new();
        if (clock is not null)
        {
            services.AddSingleton(clock);
        }

        services.AddInventoryManagerData(AppVersion);
        if (settingsStoreOverride is not null)
        {
            services.AddSingleton(settingsStoreOverride);
        }

        await using ServiceProvider provider = services.BuildServiceProvider();
        IInventoryWorkspace workspace = provider.GetRequiredService<IInventoryWorkspace>();

        try
        {
            string databasePath = options.DatabasePath ?? await ResolveDatabasePathAsync(provider, cancellationToken);
            await workspace.OpenAsync(
                databasePath,
                remember: false,
                readOnly: false,
                cancellationToken: cancellationToken);

            return options.Command switch
            {
                WebCommandKind.Serve => await RunServeAsync(
                    databasePath,
                    options,
                    provider,
                    output,
                    error,
                    onServerStarted,
                    cancellationToken),

                WebCommandKind.UsersList => await RunUsersListAsync(
                    provider.GetRequiredService<IAppUserService>(),
                    output,
                    cancellationToken),

                WebCommandKind.UsersAdd => await RunUsersAddAsync(
                    provider.GetRequiredService<IAppUserService>(),
                    options,
                    input,
                    output,
                    error,
                    isInputRedirected,
                    interactivePasswordRead,
                    cancellationToken),

                WebCommandKind.UsersRename => await RunUsersRenameAsync(
                    provider.GetRequiredService<IAppUserService>(),
                    options,
                    output,
                    cancellationToken),

                WebCommandKind.UsersResetPassword => await RunUsersResetPasswordAsync(
                    provider.GetRequiredService<IAppUserService>(),
                    options,
                    input,
                    output,
                    error,
                    isInputRedirected,
                    interactivePasswordRead,
                    cancellationToken),

                WebCommandKind.UsersDelete => await RunUsersDeleteAsync(
                    provider.GetRequiredService<IAppUserService>(),
                    options,
                    output,
                    cancellationToken),

                _ => 2,
            };
        }
        catch (OperationCanceledException)
        {
            return 130;
        }
        catch (Exception exception)
        {
            await WriteLineSafeAsync(error, "Inventory Manager Web: " + exception.Message);
            return 1;
        }
        finally
        {
            await workspace.CloseAsync();
        }
    }

    private static async Task<int> RunServeAsync(
        string databasePath,
        WebCommandLineOptions options,
        IServiceProvider provider,
        TextWriter output,
        TextWriter error,
        Action<StandaloneWebServer>? onServerStarted,
        CancellationToken cancellationToken)
    {
        StandaloneServerOptions serverOptions = options.ToStandaloneServerOptions();
        TimeProvider clock = provider.GetRequiredService<TimeProvider>();
        IInventoryProfileCatalog profileCatalog = provider.GetRequiredService<IInventoryProfileCatalog>();

        await using StandaloneWebServer server = await StandaloneWebServer.StartAsync(
            databasePath,
            serverOptions,
            clock,
            profileCatalog,
            cancellationToken: cancellationToken);

        await WriteLineSafeAsync(
            output,
            $"Inventory Manager Web listening on {string.Join(", ", server.Urls)} (database: {Path.GetFileName(databasePath)})");

        if (serverOptions.ProxyTrust is not null)
        {
            await WriteLineSafeAsync(
                output,
                $"Trusted reverse proxies: {serverOptions.ProxyTrust.FormatSummary()}");
        }

        if (!IPAddress.IsLoopback(serverOptions.BindAddress) && !serverOptions.UseHttps)
        {
            string warning = serverOptions.ProxyTrust is null
                ? "Warning: Plain HTTP is bound to a non-loopback address. Passwords and session cookies travel in cleartext unless you use --https or terminate TLS at a trusted reverse proxy."
                : "Warning: Plain HTTP is bound to a non-loopback address with --trust-proxy. Ensure firewall rules restrict direct access to the trusted proxy, or prefer --bind 127.0.0.1 or --https.";

            await WriteLineSafeAsync(error, warning);
        }

        await FlushSafeAsync(output);
        onServerStarted?.Invoke(server);

        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown on SIGINT/SIGTERM.
        }

        await WriteLineSafeAsync(output, "Shutting down Inventory Manager Web...");
        return 0;
    }

    private static async Task<int> RunUsersListAsync(
        IAppUserService users,
        TextWriter output,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<AppUserSummary> list = await users.ListAsync(cancellationToken);

        if (list.Count == 0)
        {
            await WriteLineSafeAsync(output, "No web users found.");
            return 0;
        }

        foreach (AppUserSummary user in list)
        {
            string createdAt = user.CreatedAt.ToUniversalTime()
                .ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture);

            await WriteLineSafeAsync(output, $"{user.UserName} (created {createdAt})");
        }

        return 0;
    }

    private static async Task<int> RunUsersAddAsync(
        IAppUserService users,
        WebCommandLineOptions options,
        TextReader input,
        TextWriter output,
        TextWriter error,
        bool isInputRedirected,
        Func<string>? interactivePasswordRead,
        CancellationToken cancellationToken)
    {
        string userName = NameRules.NormalizeUserName(RequireOption(options.UserName, "username"));

        string password = await ConsolePasswordReader.ReadNewPasswordAsync(
            options.PasswordFromStdIn,
            input,
            error,
            isInputRedirected,
            interactivePasswordRead,
            cancellationToken);

        AppUserSummary created = await users.CreateAsync(
            userName,
            password,
            cancellationToken);

        await WriteLineSafeAsync(output, $"Added user '{created.UserName}'.");
        return 0;
    }

    private static async Task<int> RunUsersRenameAsync(
        IAppUserService users,
        WebCommandLineOptions options,
        TextWriter output,
        CancellationToken cancellationToken)
    {
        string userName = RequireOption(options.UserName, "username");
        string newUserName = RequireOption(options.NewUserName, "new username");

        AppUserSummary existing = await FindUserByNameAsync(users, userName, cancellationToken);
        AppUserSummary renamed = await users.RenameAsync(existing.Id, newUserName, cancellationToken);

        await WriteLineSafeAsync(output, $"Renamed user '{existing.UserName}' to '{renamed.UserName}'.");
        return 0;
    }

    private static async Task<int> RunUsersResetPasswordAsync(
        IAppUserService users,
        WebCommandLineOptions options,
        TextReader input,
        TextWriter output,
        TextWriter error,
        bool isInputRedirected,
        Func<string>? interactivePasswordRead,
        CancellationToken cancellationToken)
    {
        string userName = RequireOption(options.UserName, "username");
        AppUserSummary existing = await FindUserByNameAsync(users, userName, cancellationToken);

        string password = await ConsolePasswordReader.ReadNewPasswordAsync(
            options.PasswordFromStdIn,
            input,
            error,
            isInputRedirected,
            interactivePasswordRead,
            cancellationToken);

        await users.ResetPasswordAsync(existing.Id, password, cancellationToken);

        await WriteLineSafeAsync(
            output,
            $"Reset password for user '{existing.UserName}'. Restart any running web server to drop existing sessions immediately.");
        return 0;
    }

    private static async Task<int> RunUsersDeleteAsync(
        IAppUserService users,
        WebCommandLineOptions options,
        TextWriter output,
        CancellationToken cancellationToken)
    {
        string userName = RequireOption(options.UserName, "username");
        AppUserSummary existing = await FindUserByNameAsync(users, userName, cancellationToken);
        await users.DeleteAsync(existing.Id, cancellationToken);

        await WriteLineSafeAsync(output, $"Deleted user '{existing.UserName}'.");
        return 0;
    }

    private static string RequireOption(string? value, string name) =>
        value ?? throw new InvalidOperationException($"Missing required {name} argument.");

    private static async Task<AppUserSummary> FindUserByNameAsync(
        IAppUserService users,
        string userName,
        CancellationToken cancellationToken)
    {
        string normalized = NameRules.NormalizeUserName(userName);
        IReadOnlyList<AppUserSummary> list = await users.ListAsync(cancellationToken);

        AppUserSummary? match = list.FirstOrDefault(
            user => string.Equals(user.UserName, normalized, StringComparison.OrdinalIgnoreCase));

        return match ?? throw new InventoryRuleException($"User '{normalized}' was not found.");
    }

    private static async Task<string> ResolveDatabasePathAsync(
        IServiceProvider provider,
        CancellationToken cancellationToken)
    {
        IWorkspaceSettingsStore settingsStore = provider.GetRequiredService<IWorkspaceSettingsStore>();
        WorkspaceSettings settings = await settingsStore.LoadAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(settings.LastDatabasePath))
        {
            throw new InventoryFileException(
                "No database was specified. Pass --database <path>, or open a database in the desktop app first.");
        }

        return settings.LastDatabasePath;
    }

    private static async Task WriteLineSafeAsync(TextWriter writer, string message)
    {
        try
        {
            await writer.WriteLineAsync(message);
        }
        catch (IOException)
        {
            // No channel left; the exit code still reports the outcome.
        }
    }

    private static async Task FlushSafeAsync(TextWriter writer)
    {
        try
        {
            await writer.FlushAsync();
        }
        catch (IOException)
        {
            // No channel left; the exit code still reports the outcome.
        }
    }
}
