using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Models;
using InventoryManager.Core.Security;
using InventoryManager.Data.Services;
using InventoryManager.Data.Settings;
using InventoryManager.Server;

namespace InventoryManager.Tests.Support;

/// <summary>
/// Hands out free loopback ports without ever handing the same one to two tests
/// in this process. The operating system chooses the port, so it is free at the
/// moment of the check; Kestrel binds it moments later.
/// </summary>
public static class FreePort
{
    private static readonly HashSet<int> _reserved = [];
    private static readonly object _gate = new();

    public static int Reserve()
    {
        lock (_gate)
        {
            for (int attempt = 0; attempt < 200; attempt++)
            {
                using TcpListener listener = new(IPAddress.Loopback, 0);
                listener.Start();

                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                listener.Stop();

                if (_reserved.Add(port))
                {
                    return port;
                }
            }
        }

        throw new InvalidOperationException("No free loopback port could be reserved.");
    }
}

/// <summary>
/// Builds the embedded server over a real temporary database. The settings
/// store deliberately points at the database directory, never the user profile.
/// </summary>
public static class TestServerFactory
{
    public static InventoryWebServer Create(
        TestDatabase database,
        TimeProvider clock,
        IInventoryWorkspace? workspace = null,
        IWorkspaceSettingsStore? settingsStore = null) =>
        new(
            workspace ?? database.Workspace,
            settingsStore ?? new JsonWorkspaceSettingsStore(database.SettingsPath),
            clock);

    public static ServerSettings EnabledSettings(int port) => new(
        Enabled: true,
        BindAddress: ServerSettings.LoopbackAddress,
        Port: port,
        UseHttps: false);
}

/// <summary>
/// A workspace that reports a chosen active path. Used for the "no database is
/// open" branches without touching a real database.
/// </summary>
public sealed class StubWorkspace : IInventoryWorkspace
{
    private string? _currentDatabasePath;
    private int _pathReads;

    public StubWorkspace(
        string? currentDatabasePath = null,
        WorkspaceSettings? settings = null)
    {
        _currentDatabasePath = currentDatabasePath;
        Settings = settings ?? WorkspaceSettings.Empty;
    }

    /// <summary>Throws from the Nth read of <see cref="CurrentDatabasePath"/>.</summary>
    public int? FailPathReadNumber { get; set; }

    public Exception PathReadFailure { get; set; } = new IOException("The active database path is unavailable.");

    public string? CurrentDatabasePath
    {
        get
        {
            _pathReads++;

            if (_pathReads == FailPathReadNumber)
            {
                throw PathReadFailure;
            }

            return _currentDatabasePath;
        }

        set => _currentDatabasePath = value;
    }

    public WorkspaceSettings Settings { get; set; }

    public Exception? GetSettingsFailure { get; set; }

    public List<ServerSettings> SavedServers { get; } = [];

    public string GetDefaultDatabasePath() => Path.Combine(Path.GetTempPath(), "stub-inventory.db");

    public Task<WorkspaceSettings> GetSettingsAsync(CancellationToken cancellationToken = default) =>
        GetSettingsFailure is null
            ? Task.FromResult(Settings)
            : Task.FromException<WorkspaceSettings>(GetSettingsFailure);

    public Task SaveThemeAsync(ThemePreference theme, CancellationToken cancellationToken = default)
    {
        Settings = Settings with { Theme = theme };
        return Task.CompletedTask;
    }

    public Task SaveZoomAsync(
        double treeZoom,
        double detailZoom,
        CancellationToken cancellationToken = default)
    {
        Settings = Settings with { TreeZoom = treeZoom, DetailZoom = detailZoom };
        return Task.CompletedTask;
    }

    public Task SaveServerAsync(
        ServerSettings server,
        CancellationToken cancellationToken = default)
    {
        Settings = Settings with { Server = ServerSettings.Normalize(server) };
        SavedServers.Add(Settings.Server);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<string>> GetAppliedMigrationsAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task OpenAsync(
        string databasePath,
        bool remember = true,
        bool readOnly = false,
        CancellationToken cancellationToken = default)
    {
        CurrentDatabasePath = databasePath;
        return Task.CompletedTask;
    }

    public Task CreateAsync(string databasePath, CancellationToken cancellationToken = default)
    {
        CurrentDatabasePath = databasePath;
        return Task.CompletedTask;
    }

    public Task CloseAsync()
    {
        CurrentDatabasePath = null;
        return Task.CompletedTask;
    }
}

/// <summary>
/// An in-memory settings store whose read can start failing. Used to prove that
/// a settings read failure is reported instead of silently disabling the server.
/// </summary>
public sealed class SwitchableSettingsStore : IWorkspaceSettingsStore
{
    public WorkspaceSettings Settings { get; set; } = WorkspaceSettings.Empty;

    public Exception? LoadFailure { get; set; }

    public Task<WorkspaceSettings> LoadAsync(CancellationToken cancellationToken = default) =>
        LoadFailure is null
            ? Task.FromResult(Settings)
            : Task.FromException<WorkspaceSettings>(LoadFailure);

    public Task SaveAsync(WorkspaceSettings settings, CancellationToken cancellationToken = default)
    {
        Settings = settings;
        return Task.CompletedTask;
    }

    public Task SaveThemeAsync(ThemePreference theme, CancellationToken cancellationToken = default)
    {
        Settings = Settings with { Theme = theme };
        return Task.CompletedTask;
    }

    public Task SaveZoomAsync(
        double treeZoom,
        double detailZoom,
        CancellationToken cancellationToken = default)
    {
        Settings = Settings with { TreeZoom = treeZoom, DetailZoom = detailZoom };
        return Task.CompletedTask;
    }

    public Task SaveServerAsync(
        ServerSettings server,
        CancellationToken cancellationToken = default)
    {
        Settings = Settings with { Server = ServerSettings.Normalize(server) };
        return Task.CompletedTask;
    }
}

/// <summary>
/// A self-signed PFX in a temporary directory, plus the password environment
/// variable the server reads. Disposing restores the previous environment.
/// </summary>
public sealed class TestCertificate : IDisposable
{
    public const string Password = "inventory-manager-test-certificate";

    private readonly string? _previousPassword;

    private TestCertificate(string path, string? previousPassword)
    {
        Path = path;
        _previousPassword = previousPassword;
    }

    public string Path { get; }

    public static TestCertificate Create(string directory)
    {
        using RSA rsa = RSA.Create(2048);
        CertificateRequest request = new(
            "CN=127.0.0.1",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(
            new X509SubjectKeyIdentifierExtension(request.PublicKey, critical: false));

        using X509Certificate2 certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddDays(1));

        string path = System.IO.Path.Combine(directory, "test-server.pfx");
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, Password));

        string? previous = Environment.GetEnvironmentVariable(
            InventoryWebServer.CertificatePasswordEnvironmentVariable);
        Environment.SetEnvironmentVariable(
            InventoryWebServer.CertificatePasswordEnvironmentVariable,
            Password);

        return new TestCertificate(path, previous);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(
            InventoryWebServer.CertificatePasswordEnvironmentVariable,
            _previousPassword);

        try
        {
            File.Delete(Path);
        }
        catch (IOException)
        {
            // The temporary database directory is removed by its owner anyway.
        }
    }
}

/// <summary>
/// A real Kestrel server over a real SQLite database, plus a cookie-aware
/// <see cref="HttpClient"/>. Disposing it stops the server before the database
/// is disposed by the test.
/// </summary>
public sealed class WebServerHarness : IAsyncDisposable
{
    public const string DefaultUserName = "alice";
    public const string DefaultPassword = "correct horse battery";

    private readonly bool _trustAnyCertificate;
    private readonly string _scheme;
    private readonly int _port;

    private WebServerHarness(
        TestDatabase database,
        AppUserService users,
        InventoryWebServer server,
        HttpClient client,
        ServerStatus status,
        string baseUrl,
        string userName,
        string password,
        bool trustAnyCertificate,
        string scheme,
        int port)
    {
        Database = database;
        Users = users;
        Server = server;
        Client = client;
        Status = status;
        BaseUrl = baseUrl;
        UserName = userName;
        Password = password;
        _trustAnyCertificate = trustAnyCertificate;
        _scheme = scheme;
        _port = port;
    }

    public TestDatabase Database { get; }

    public AppUserService Users { get; }

    public InventoryWebServer Server { get; }

    public HttpClient Client { get; }

    public ServerStatus Status { get; }

    public string BaseUrl { get; }

    public string UserName { get; }

    public string Password { get; }

    public static async Task<WebServerHarness> StartAsync(
        TestDatabase database,
        TimeProvider clock,
        string userName = DefaultUserName,
        string password = DefaultPassword,
        ServerSettings? settings = null,
        string? connectHost = null,
        bool trustAnyCertificate = false,
        IWorkspaceSettingsStore? settingsStore = null)
    {
        AppUserService users = new(database.Contexts, clock);
        await users.CreateAsync(userName, password, CancellationToken.None);

        InventoryWebServer server = TestServerFactory.Create(
            database,
            clock,
            settingsStore: settingsStore);
        ServerStatus status = ServerStatus.Stopped;

        int attempts = settings is null ? 5 : 1;

        for (int attempt = 0; attempt < attempts; attempt++)
        {
            ServerSettings desired = settings is null
                ? TestServerFactory.EnabledSettings(FreePort.Reserve())
                : settings with { Port = FreePort.Reserve() };

            status = await server.ApplyAsync(desired, CancellationToken.None);

            if (status.IsRunning)
            {
                break;
            }
        }

        if (!status.IsRunning)
        {
            await server.DisposeAsync();
            throw new InvalidOperationException(
                $"The test web server did not start: {status.LastError}");
        }

        // The addresses feature reports the bound address (for 0.0.0.0 that is
        // not a connectable host on every platform), so the harness builds the
        // client URL from the requested host and the real port.
        Uri bound = new(status.Urls[0]);
        string host = connectHost ?? ServerSettings.LoopbackAddress;
        string scheme = bound.Scheme;
        string baseUrl = $"{scheme}://{host}:{bound.Port}/";

        SocketsHttpHandler handler = CreateHandler(trustAnyCertificate);

        return new WebServerHarness(
            database,
            users,
            server,
            new HttpClient(handler) { BaseAddress = new Uri(baseUrl) },
            status,
            baseUrl,
            userName,
            password,
            trustAnyCertificate,
            scheme,
            bound.Port);
    }

    public async Task<HttpResponseMessage> LoginAsync(
        string? userName = null,
        string? password = null) =>
        await Client.PostAsync(
            "api/auth/login",
            JsonBody(new { userName = userName ?? UserName, password = password ?? Password }));

    /// <summary>
    /// A second cookie jar, so a test can hold two independent sessions for the
    /// same user. The caller owns and disposes the client.
    /// </summary>
    public HttpClient CreateClient(string? host = null, string? sourceAddress = null)
    {
        string baseUrl = host is null
            ? BaseUrl
            : $"{_scheme}://{host}:{_port}/";

        return new HttpClient(CreateHandler(_trustAnyCertificate, sourceAddress))
        {
            BaseAddress = new Uri(baseUrl),
        };
    }

    private static SocketsHttpHandler CreateHandler(
        bool trustAnyCertificate,
        string? sourceAddress = null)
    {
        SocketsHttpHandler handler = new()
        {
            CookieContainer = new CookieContainer(),
            UseCookies = true,
            AllowAutoRedirect = false,
            UseProxy = false,
        };

        if (trustAnyCertificate)
        {
            handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        }

        if (sourceAddress is not null)
        {
            IPAddress source = IPAddress.Parse(sourceAddress);
            handler.ConnectCallback = async (context, cancellationToken) =>
            {
                Socket socket = new(source.AddressFamily, SocketType.Stream, ProtocolType.Tcp);

                try
                {
                    socket.Bind(new IPEndPoint(source, 0));
                    await socket.ConnectAsync(context.DnsEndPoint, cancellationToken);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            };
        }

        return handler;
    }

    public static StringContent JsonBody<T>(T value) =>
        new(JsonSerializer.Serialize(value, JsonTestOptions.Default), Encoding.UTF8, "application/json");

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await Server.StopAsync();
        Server.Dispose();
    }
}

/// <summary>
/// A request body that reports when the server has started reading it, then
/// waits for the test to release it. Used to hold a request across a server
/// stop or a database switch without sleeping.
/// </summary>
public sealed class GatedRequestContent : HttpContent
{
    private readonly byte[] _payload;
    private readonly TaskCompletionSource<bool> _started =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> _release =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public GatedRequestContent(string json)
    {
        _payload = Encoding.UTF8.GetBytes(json);
        Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
    }

    public Task Started => _started.Task;

    public void Release() => _release.TrySetResult(true);

    protected override async Task SerializeToStreamAsync(
        Stream stream,
        TransportContext? context)
    {
        // Send the first byte so Kestrel has dispatched the request and the
        // endpoint is genuinely waiting on the body, then hold the rest.
        await stream.WriteAsync(_payload.AsMemory(0, 1));
        await stream.FlushAsync();
        _started.TrySetResult(true);
        await _release.Task;
        await stream.WriteAsync(_payload.AsMemory(1));
    }

    protected override bool TryComputeLength(out long length)
    {
        length = _payload.Length;
        return true;
    }
}

/// <summary>
/// A password hasher whose first <see cref="VerifyAsync"/> waits at a gate. The
/// test can commit a reset between verification and the conditional rehash.
/// </summary>
public sealed class ControllablePasswordHasher : IPasswordHasher
{
    private readonly PasswordHasherService _inner = new();
    private readonly TaskCompletionSource<bool> _verifyStarted =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> _verifyRelease =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _verifyCalls;

    public Task VerifyStarted => _verifyStarted.Task;

    public void ReleaseVerify() => _verifyRelease.TrySetResult(true);

    public async Task<bool> VerifyAsync(
        string? password,
        string? encoded,
        CancellationToken cancellationToken = default)
    {
        if (Interlocked.Increment(ref _verifyCalls) == 1)
        {
            _verifyStarted.TrySetResult(true);
            await _verifyRelease.Task.WaitAsync(cancellationToken);
        }

        return await _inner.VerifyAsync(password, encoded, cancellationToken);
    }

    public Task<string> HashAsync(string password, CancellationToken cancellationToken = default) =>
        _inner.HashAsync(password, cancellationToken);

    public Task<bool> VerifyDummyAsync(
        string? password,
        CancellationToken cancellationToken = default) =>
        _inner.VerifyDummyAsync(password, cancellationToken);

    public bool NeedsRehash(string? encoded) => _inner.NeedsRehash(encoded);
}

/// <summary>Shared JSON options for request and response bodies in server tests.</summary>
public static class JsonTestOptions
{
    public static JsonSerializerOptions Default { get; } = Create();

    private static JsonSerializerOptions Create()
    {
        JsonSerializerOptions options = new(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        T? value = await response.Content.ReadFromJsonAsync<T>(Default);
        return value ?? throw new InvalidOperationException("The response body was empty.");
    }
}

/// <summary>
/// Wraps a real user store and holds the first <see cref="ListAsync"/> call at a
/// gate, so a view-model test can observe a genuinely busy state.
/// </summary>
public sealed class GatedAppUserService : IAppUserService
{
    private readonly IAppUserService _inner;
    private readonly TaskCompletionSource<bool> _started =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> _gate =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _listCalls;

    public GatedAppUserService(IAppUserService inner)
    {
        _inner = inner;
    }

    public Task Started => _started.Task;

    public void Release() => _gate.TrySetResult(true);

    public async Task<IReadOnlyList<AppUserSummary>> ListAsync(
        CancellationToken cancellationToken = default)
    {
        if (Interlocked.Increment(ref _listCalls) == 1)
        {
            _started.TrySetResult(true);
            await _gate.Task.WaitAsync(cancellationToken);
        }

        return await _inner.ListAsync(cancellationToken);
    }

    public Task<AppUserSummary?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        _inner.GetAsync(id, cancellationToken);

    public Task<AppUserSummary> CreateAsync(
        string userName,
        string password,
        CancellationToken cancellationToken = default) =>
        _inner.CreateAsync(userName, password, cancellationToken);

    public Task<AppUserSummary> RenameAsync(
        Guid id,
        string userName,
        CancellationToken cancellationToken = default) =>
        _inner.RenameAsync(id, userName, cancellationToken);

    public Task ChangePasswordAsync(
        Guid id,
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default) =>
        _inner.ChangePasswordAsync(id, currentPassword, newPassword, cancellationToken);

    public Task ResetPasswordAsync(
        Guid id,
        string newPassword,
        CancellationToken cancellationToken = default) =>
        _inner.ResetPasswordAsync(id, newPassword, cancellationToken);

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
        _inner.DeleteAsync(id, cancellationToken);

    public Task<AppUserSummary?> AuthenticateAsync(
        string userName,
        string password,
        CancellationToken cancellationToken = default) =>
        _inner.AuthenticateAsync(userName, password, cancellationToken);
}

/// <summary>A user store whose operations fail, for view-model error mapping.</summary>
public sealed class ThrowingAppUserService : IAppUserService
{
    public Exception Failure { get; set; } = new InvalidOperationException("The store failed.");

    public Exception? ListFailure { get; set; }

    public IReadOnlyList<AppUserSummary> Users { get; set; } = [];

    public Task<IReadOnlyList<AppUserSummary>> ListAsync(CancellationToken cancellationToken = default) =>
        ListFailure is null
            ? Task.FromResult(Users)
            : Task.FromException<IReadOnlyList<AppUserSummary>>(ListFailure);

    public Task<AppUserSummary?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult<AppUserSummary?>(Users.FirstOrDefault(user => user.Id == id));

    public Task<AppUserSummary> CreateAsync(
        string userName,
        string password,
        CancellationToken cancellationToken = default) =>
        Task.FromException<AppUserSummary>(Failure);

    public Task<AppUserSummary> RenameAsync(
        Guid id,
        string userName,
        CancellationToken cancellationToken = default) =>
        Task.FromException<AppUserSummary>(Failure);

    public Task ChangePasswordAsync(
        Guid id,
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default) =>
        Task.FromException(Failure);

    public Task ResetPasswordAsync(
        Guid id,
        string newPassword,
        CancellationToken cancellationToken = default) =>
        Task.FromException(Failure);

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromException(Failure);

    public Task<AppUserSummary?> AuthenticateAsync(
        string userName,
        string password,
        CancellationToken cancellationToken = default) =>
        Task.FromException<AppUserSummary?>(Failure);
}
