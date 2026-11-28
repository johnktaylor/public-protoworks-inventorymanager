using System.Diagnostics;
using System.Security.Cryptography;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Data.Services;
using InventoryManager.Server.Hosting;

namespace InventoryManager.Server;

/// <summary>
/// Owns the in-process Kestrel server that follows the desktop's active
/// database. It reads the workspace and application settings, but every data
/// operation inside a running server uses a context factory fixed to the
/// database path captured at start, so a database switch can never redirect an
/// in-flight request.
/// </summary>
/// <remarks>
/// A start failure is recorded in <see cref="Status"/> and never thrown: the
/// desktop keeps working, and the settings window explains what to fix. A stop
/// can fail, and then the status says the server is still running; the desktop
/// must not switch databases until a stop succeeds.
/// </remarks>
public sealed class InventoryWebServer : IWebSessionInvalidator, IDisposable, IAsyncDisposable
{
    /// <summary>
    /// Environment variable that holds the PFX password. The password is never
    /// written to settings, a database, an export, or a log.
    /// </summary>
    public const string CertificatePasswordEnvironmentVariable = "INVENTORYMANAGER_CERT_PASSWORD";

    private readonly IInventoryWorkspace _workspace;
    private readonly IWorkspaceSettingsStore _settingsStore;
    private readonly TimeProvider _clock;
    private readonly IInventoryProfileCatalog _profileCatalog;
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

    private RunningServer? _running;
    private ServerStatus _status = ServerStatus.Stopped;
    private bool _disposed;

    public InventoryWebServer(
        IInventoryWorkspace workspace,
        IWorkspaceSettingsStore settingsStore,
        TimeProvider timeProvider,
        IInventoryProfileCatalog? profileCatalog = null)
    {
        _workspace = workspace;
        _settingsStore = settingsStore;
        _clock = timeProvider;
        _profileCatalog = profileCatalog ?? InventoryProfileCatalog.BuiltIn;
    }

    /// <summary>
    /// The current running state. Callers read this after they apply settings or
    /// open a database; the server does not push changes.
    /// </summary>
    public ServerStatus Status => _status;

    /// <summary>
    /// Reads the persisted settings and applies them. Used after a database opens
    /// and at startup. A disabled server is stopped; an enabled one is started.
    /// A settings read failure is reported in the status instead of being treated
    /// as a clean "disabled".
    /// </summary>
    public async Task<ServerStatus> StartIfEnabledAsync(CancellationToken cancellationToken = default)
    {
        WorkspaceSettings settings;

        try
        {
            settings = await _settingsStore.LoadAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            Trace.TraceError($"The web server settings could not be read: {exception}");

            RunningServer? running = _running;

            return await ReportUnavailableAsync(
                running is null
                    ? "The web server settings could not be read. The server was not started."
                    : "The web server settings could not be read. The running server was left unchanged.",
                cancellationToken);
        }

        return await ApplyAsync(settings.Server, cancellationToken);
    }

    /// <summary>
    /// Applies a configuration immediately. Returns the resulting status instead
    /// of throwing, so callers can show a clear message and keep running.
    /// </summary>
    public async Task<ServerStatus> ApplyAsync(
        ServerSettings settings,
        CancellationToken cancellationToken = default)
    {
        ServerSettings normalized = ServerSettings.Normalize(settings);

        if (_disposed)
        {
            return _status;
        }

        try
        {
            await _lifecycleGate.WaitAsync(cancellationToken);
        }
        catch (ObjectDisposedException)
        {
            return _status;
        }

        try
        {
            if (!normalized.Enabled)
            {
                string? disableStopError = await StopRunningAsync();

                return disableStopError is null
                    ? SetStatus(ServerStatus.Stopped)
                    : SetStatus(StopFailure(disableStopError));
            }

            string? databasePath = _workspace.CurrentDatabasePath;

            if (databasePath is null)
            {
                return await FailStartAsync(
                    "Open an inventory database before enabling the web server.",
                    databasePath: null);
            }

            IReadOnlyList<AppUserSummary> users;

            try
            {
                // Read the user list through the same fixed factory the running
                // server will use, never through the desktop's mutable locator.
                AppUserService userService = new(new ServerDbContextFactory(databasePath), _clock);
                users = await userService.ListAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                Trace.TraceError($"The web server users could not be read: {exception}");

                return await FailStartAsync(
                    "The web server users could not be read, so the server was not started.",
                    databasePath);
            }

            if (users.Count == 0)
            {
                return await FailStartAsync(
                    "Add at least one user before enabling the web server.",
                    databasePath);
            }

            if (normalized.UseHttps && normalized.CertificatePath is null)
            {
                return await FailStartAsync(
                    "Choose a PFX certificate file before enabling HTTPS.",
                    databasePath);
            }

            if (normalized.UseHttps && !File.Exists(normalized.CertificatePath))
            {
                return await FailStartAsync(
                    "The HTTPS certificate file was not found.",
                    databasePath);
            }

            if (_running is not null && _running.Matches(normalized, databasePath))
            {
                // A matching healthy server clears any warning left by an earlier
                // unreadable settings read.
                return SetStatus(new ServerStatus(
                    true,
                    _running.Urls,
                    null,
                    databasePath,
                    _running.Settings));
            }

            string? stopError = await StopRunningAsync();

            if (stopError is not null)
            {
                return SetStatus(StopFailure(stopError));
            }

            try
            {
                RunningServer running = await RunningServer.StartAsync(
                    _clock,
                    RunningServerConfig.FromDesktopSettings(normalized),
                    databasePath,
                    ReadCertificatePassword(),
                    _profileCatalog,
                    cancellationToken);

                _running = running;

                return SetStatus(new ServerStatus(
                    true,
                    running.Urls,
                    null,
                    databasePath,
                    running.Settings));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                return SetStatus(new ServerStatus(
                    false,
                    [],
                    DescribeStartFailure(exception),
                    databasePath));
            }
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <summary>
    /// Stops the server. Safe to call when it is already stopped. When the stop
    /// fails, <see cref="ServerStatus.IsRunning"/> stays true and
    /// <see cref="ServerStatus.LastError"/> explains why; the caller must not
    /// switch databases in that case.
    /// </summary>
    public async Task<ServerStatus> StopAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return _status;
        }

        try
        {
            await _lifecycleGate.WaitAsync(cancellationToken);
        }
        catch (ObjectDisposedException)
        {
            return _status;
        }

        try
        {
            string? stopError = await StopRunningAsync();

            return stopError is null
                ? SetStatus(ServerStatus.Stopped)
                : SetStatus(StopFailure(stopError));
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <summary>
    /// Drops every live session for a user. Called after the desktop deletes a
    /// user or resets a password.
    /// </summary>
    public void InvalidateUser(Guid userId) =>
        _running?.Sessions.RemoveForUser(userId);

    /// <summary>
    /// Last-resort shutdown for hosts that do not take the explicit async path.
    /// The desktop awaits <see cref="DisposeAsync"/>; this fire-and-forget call is
    /// only a safety net because IDisposable cannot await.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _ = StopAndDisposeGateAsync();
    }

    /// <summary>
    /// Stops the server and releases the lifecycle gate. Called from the desktop's
    /// async shutdown path after the last in-flight operation.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopAndDisposeGateAsync();
    }

    private async Task StopAndDisposeGateAsync()
    {
        try
        {
            try
            {
                await _lifecycleGate.WaitAsync();
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            try
            {
                await StopRunningAsync();
            }
            finally
            {
                _lifecycleGate.Release();
            }
        }
        catch (Exception exception)
        {
            Trace.TraceError($"The embedded web server could not be shut down cleanly: {exception}");
        }
        finally
        {
            _lifecycleGate.Dispose();
        }
    }

    /// <summary>
    /// Stops and disposes the running server. On failure the running instance is
    /// kept, so a later stop can try again and the status can tell the truth.
    /// </summary>
    private async Task<string?> StopRunningAsync()
    {
        RunningServer? running = _running;

        if (running is null)
        {
            return null;
        }

        string? error = await running.StopAsync();

        if (error is not null)
        {
            return $"{error} The database was not switched.";
        }

        _running = null;

        try
        {
            await running.DisposeAsync();
        }
        catch (Exception exception)
        {
            Trace.TraceError($"The embedded web server could not be disposed: {exception}");
        }

        return null;
    }

    private async Task<ServerStatus> FailStartAsync(string message, string? databasePath)
    {
        string? stopError = await StopRunningAsync();

        return stopError is null
            ? SetStatus(new ServerStatus(false, [], message, databasePath))
            : SetStatus(StopFailure(stopError));
    }

    private async Task<ServerStatus> ReportUnavailableAsync(
        string message,
        CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            return _status;
        }

        try
        {
            await _lifecycleGate.WaitAsync(cancellationToken);
        }
        catch (ObjectDisposedException)
        {
            return _status;
        }

        try
        {
            RunningServer? running = _running;

            return SetStatus(new ServerStatus(
                running is not null,
                running?.Urls ?? [],
                message,
                running?.DatabasePath,
                running?.Settings));
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <summary>
    /// A failed stop means the old server may still be listening and using the old
    /// database, so the status keeps <see cref="ServerStatus.IsRunning"/> true.
    /// </summary>
    private ServerStatus StopFailure(string error)
    {
        RunningServer? running = _running;

        return new ServerStatus(
            running is not null,
            running?.Urls ?? [],
            error,
            running?.DatabasePath,
            running?.Settings);
    }

    private ServerStatus SetStatus(ServerStatus status)
    {
        _status = status;
        return status;
    }

    private static string? ReadCertificatePassword()
    {
        string? password = Environment.GetEnvironmentVariable(CertificatePasswordEnvironmentVariable);
        return string.IsNullOrEmpty(password) ? null : password;
    }

    private static string DescribeStartFailure(Exception exception) => exception switch
    {
        CryptographicException =>
            "The HTTPS certificate could not be loaded. If it is password-protected, " +
            $"set the {CertificatePasswordEnvironmentVariable} environment variable.",
        UnauthorizedAccessException =>
            "The HTTPS certificate file could not be read.",
        IOException =>
            "The web server could not bind to the configured address and port. " +
            "The port may already be in use.",
        _ =>
            "The web server could not start. Check the address, port, and certificate, then try again.",
    };
}
