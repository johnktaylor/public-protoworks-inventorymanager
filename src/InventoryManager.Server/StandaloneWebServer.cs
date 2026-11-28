using System.Diagnostics;
using System.Security.Cryptography;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Data.Services;
using InventoryManager.Server.Hosting;

namespace InventoryManager.Server;

/// <summary>
/// Runs one headless Kestrel instance against a single opened inventory
/// database, sharing the exact same endpoints, security middleware, and SPA
/// serving as the desktop's embedded <see cref="InventoryWebServer"/>.
/// </summary>
public sealed class StandaloneWebServer : IAsyncDisposable
{
    private readonly RunningServer _running;
    private int _stopped;
    private int _disposed;

    private StandaloneWebServer(RunningServer running, StandaloneServerOptions options)
    {
        _running = running;
        Options = options;
    }

    public string DatabasePath => _running.DatabasePath;

    public IReadOnlyList<string> Urls => _running.Urls;

    public StandaloneServerOptions Options { get; }

    /// <summary>
    /// Validates the target database (must contain at least one web user) and
    /// HTTPS settings, then starts Kestrel bound to a fixed context factory for
    /// <paramref name="databasePath"/>.
    /// </summary>
    public static async Task<StandaloneWebServer> StartAsync(
        string databasePath,
        StandaloneServerOptions options,
        TimeProvider? clock = null,
        IInventoryProfileCatalog? profileCatalog = null,
        string? certificatePassword = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.BindAddress);

        if (options.Port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                "Port must be between 1 and 65535.");
        }

        string? certificatePath = string.IsNullOrWhiteSpace(options.CertificatePath)
            ? null
            : Path.GetFullPath(options.CertificatePath.Trim());

        if (options.UseHttps && certificatePath is null)
        {
            throw new InventoryRuleException("Choose a PFX certificate file before enabling HTTPS.");
        }

        if (options.UseHttps && !File.Exists(certificatePath))
        {
            throw new FileNotFoundException("The HTTPS certificate file was not found.", certificatePath);
        }

        TimeProvider effectiveClock = clock ?? TimeProvider.System;
        IInventoryProfileCatalog effectiveCatalog = profileCatalog ?? InventoryProfileCatalog.BuiltIn;
        string fullDatabasePath = Path.GetFullPath(databasePath);

        if (!File.Exists(fullDatabasePath))
        {
            throw new FileNotFoundException("The inventory database file was not found.", fullDatabasePath);
        }

        AppUserService userService = new(new ServerDbContextFactory(fullDatabasePath), effectiveClock);
        IReadOnlyList<AppUserSummary> users = await userService.ListAsync(cancellationToken);

        if (users.Count == 0)
        {
            throw new InventoryRuleException(
                "Add at least one user before starting the web server. " +
                "Use 'InventoryManager.Web users add <username> --database <path>' or the desktop app.");
        }

        string? effectivePassword = certificatePassword;
        if (string.IsNullOrEmpty(effectivePassword))
        {
            string? envPassword = Environment.GetEnvironmentVariable(
                InventoryWebServer.CertificatePasswordEnvironmentVariable);
            effectivePassword = string.IsNullOrEmpty(envPassword) ? null : envPassword;
        }

        StandaloneServerOptions normalizedOptions = options with { CertificatePath = certificatePath };

        try
        {
            RunningServer running = await RunningServer.StartAsync(
                effectiveClock,
                new RunningServerConfig(
                    normalizedOptions.BindAddress,
                    normalizedOptions.Port,
                    normalizedOptions.UseHttps,
                    normalizedOptions.CertificatePath,
                    normalizedOptions.ProxyTrust),
                fullDatabasePath,
                effectivePassword,
                effectiveCatalog,
                cancellationToken);

            return new StandaloneWebServer(running, normalizedOptions);
        }
        catch (CryptographicException exception)
        {
            throw new InvalidOperationException(
                "The HTTPS certificate could not be loaded. If it is password-protected, " +
                $"set the {InventoryWebServer.CertificatePasswordEnvironmentVariable} environment variable.",
                exception);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _disposed) != 0 || Interlocked.Exchange(ref _stopped, 1) != 0)
        {
            return;
        }

        string? stopError = await _running.StopAsync(cancellationToken);
        if (stopError is not null)
        {
            Volatile.Write(ref _stopped, 0);
            throw new InvalidOperationException(stopError);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (Interlocked.Exchange(ref _stopped, 1) == 0)
        {
            await _running.StopAsync();
        }

        try
        {
            await _running.DisposeAsync();
        }
        catch (Exception exception)
        {
            Trace.TraceError($"The standalone web server could not be disposed: {exception}");
        }
    }
}
