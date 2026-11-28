using System.Globalization;
using System.Net;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Data.Settings;
using InventoryManager.Server;
using InventoryManager.Tests.Support;
using InventoryManager.Web;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// CLI parsing, user management subcommands, and headless serve lifecycle for
/// <c>InventoryManager.Web</c>.
/// </summary>
[Collection("Server tests")]
public sealed class WebHostCliTests : DatabaseTest
{
    private const string StrongPassword = "  correct horse battery staple  ";
    private const string SecondPassword = "another valid long password";

    [Fact]
    public void Parse_NoArguments_DefaultsToLoopbackServeWithoutProxyTrust()
    {
        WebCommandLineOptions options = WebCommandLine.Parse([]);

        Assert.Equal(WebCommandKind.Serve, options.Command);
        Assert.Null(options.DatabasePath);
        Assert.Equal(IPAddress.Loopback, options.BindAddress);
        Assert.Equal(ServerSettings.DefaultPort, options.Port);
        Assert.False(options.UseHttps);
        Assert.Null(options.CertificatePath);
        Assert.Null(options.ProxyTrust);
    }

    [Fact]
    public void Parse_BareTrustProxyBeforeAnotherFlag_TrustsLoopbackAndParsesNextFlag()
    {
        WebCommandLineOptions options = WebCommandLine.Parse(
            ["serve", "--database", "inventory.db", "--trust-proxy", "--port", "8080"]);

        Assert.Equal(WebCommandKind.Serve, options.Command);
        Assert.Equal(Path.GetFullPath("inventory.db"), options.DatabasePath);
        Assert.Equal(8080, options.Port);
        Assert.Equal(ProxyTrustOptions.Loopback(), options.ProxyTrust);
    }

    [Fact]
    public void Parse_RepeatedAndCommaSeparatedTrustProxyWithHops_CombinesAllEntries()
    {
        WebCommandLineOptions options = WebCommandLine.Parse(
        [
            "--bind=0.0.0.0",
            "--port=5199",
            "--trust-proxy",
            "172.18.0.2",
            "--trust-proxy=loopback,172.17.0.0/16",
            "--trust-proxy-hops",
            "2",
        ]);

        Assert.Equal(IPAddress.Any, options.BindAddress);
        Assert.Equal(5199, options.Port);
        Assert.NotNull(options.ProxyTrust);
        Assert.Equal(2, options.ProxyTrust.ForwardLimit);
        Assert.Contains(IPAddress.Loopback, options.ProxyTrust.KnownProxies);
        Assert.Contains(IPAddress.IPv6Loopback, options.ProxyTrust.KnownProxies);
        Assert.Contains(IPAddress.Parse("172.18.0.2"), options.ProxyTrust.KnownProxies);
        Assert.Equal([IPNetwork.Parse("172.17.0.0/16")], options.ProxyTrust.KnownNetworks);
    }

    [Theory]
    [InlineData("--https")]
    [InlineData("--cert", "server.pfx")]
    [InlineData("--trust-proxy-hops", "2")]
    [InlineData("--trust-proxy=")]
    [InlineData("--trust-proxy", "0.0.0.0/0")]
    [InlineData("--port", "0")]
    [InlineData("--port", "70000")]
    [InlineData("--bind", "not-an-ip")]
    [InlineData("--unknown")]
    [InlineData("users", "bogus")]
    [InlineData("users", "list", "--password-stdin")]
    [InlineData("users", "add")]
    [InlineData("users", "add", "-p")]
    [InlineData("users", "delete", "-f")]
    [InlineData("users", "rename", "onlyone")]
    public void Parse_InvalidArguments_ThrowsArgumentException(params string[] args) =>
        Assert.Throws<ArgumentException>(() => WebCommandLine.Parse(args));

    [Theory]
    [InlineData("users")]
    [InlineData("users", "--help")]
    [InlineData("users", "-h")]
    public void Parse_UsersWithoutSubcommandOrWithHelp_ReturnsHelp(params string[] args)
    {
        WebCommandLineOptions options = WebCommandLine.Parse(args);
        Assert.Equal(WebCommandKind.Help, options.Command);
    }

    [Fact]
    public async Task RunAsync_HelpFlag_PrintsUsageAndReturnsZero()
    {
        using StringWriter output = new();
        using StringWriter error = new();

        int exitCode = await WebHostRunner.RunAsync(
            ["--help"],
            TextReader.Null,
            output,
            error,
            isInputRedirected: true);

        Assert.Equal(0, exitCode);
        Assert.Contains("--trust-proxy", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("users add", output.ToString(), StringComparison.Ordinal);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public async Task RunAsync_InvalidArguments_ReturnsTwoAndWritesError()
    {
        using StringWriter output = new();
        using StringWriter error = new();

        int exitCode = await WebHostRunner.RunAsync(
            ["--port", "abc"],
            TextReader.Null,
            output,
            error,
            isInputRedirected: true);

        Assert.Equal(2, exitCode);
        Assert.Contains("Invalid --port", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_WithoutDatabaseOrSavedSetting_FailsWithClearError()
    {
        string emptySettingsPath = Path.Combine(Db.Directory, "empty-settings.json");
        JsonWorkspaceSettingsStore settingsStore = new(emptySettingsPath);
        using StringWriter output = new();
        using StringWriter error = new();

        int exitCode = await WebHostRunner.RunAsync(
            ["users", "list"],
            TextReader.Null,
            output,
            error,
            isInputRedirected: true,
            settingsStoreOverride: settingsStore);

        Assert.Equal(1, exitCode);
        Assert.Contains("--database", error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(emptySettingsPath));
    }

    [Fact]
    public async Task RunAsync_UsersLifecycle_CreatesListsRenamesResetsAndDeletesWithoutTouchingSettings()
    {
        string settingsPath = Path.Combine(Db.Directory, "never-written-settings.json");
        JsonWorkspaceSettingsStore settingsStore = new(settingsPath);

        // 1. Empty list
        (int listEmptyCode, string listEmptyOut, string listEmptyErr) =
            await RunCliAsync(["users", "list", "--database", Db.DatabasePath], settingsStore: settingsStore);
        Assert.Equal(0, listEmptyCode);
        Assert.Contains("No web users found.", listEmptyOut, StringComparison.Ordinal);
        Assert.Equal(string.Empty, listEmptyErr);

        // 2. Add first user with whitespace preserved in password via --password-stdin
        (int addAliceCode, string addAliceOut, _) = await RunCliAsync(
            ["users", "add", "Alice", "--database", Db.DatabasePath, "--password-stdin"],
            stdin: StrongPassword + Environment.NewLine,
            settingsStore: settingsStore);
        Assert.Equal(0, addAliceCode);
        Assert.Contains("Added user 'Alice'.", addAliceOut, StringComparison.Ordinal);
        Assert.NotNull(await Db.AppUsers.AuthenticateAsync("Alice", StrongPassword));

        // 3. Cannot delete last remaining user
        (int deleteLastCode, _, string deleteLastErr) = await RunCliAsync(
            ["users", "delete", "alice", "--database", Db.DatabasePath],
            settingsStore: settingsStore);
        Assert.Equal(1, deleteLastCode);
        Assert.NotEmpty(deleteLastErr);

        // 4. Add second user via interactive prompt
        Queue<string> prompts = new([SecondPassword, SecondPassword]);
        (int addBobCode, string addBobOut, _) = await RunCliAsync(
            ["users", "add", "Bob", "--database", Db.DatabasePath],
            isInputRedirected: false,
            interactivePasswordRead: () => prompts.Dequeue(),
            settingsStore: settingsStore);
        Assert.Equal(0, addBobCode);
        Assert.Contains("Added user 'Bob'.", addBobOut, StringComparison.Ordinal);

        // 5. Rename Alice -> Carol (case-insensitive lookup)
        (int renameCode, string renameOut, _) = await RunCliAsync(
            ["users", "rename", "alice", "Carol", "--database", Db.DatabasePath],
            settingsStore: settingsStore);
        Assert.Equal(0, renameCode);
        Assert.Contains("Renamed user 'Alice' to 'Carol'.", renameOut, StringComparison.Ordinal);

        // 6. Reset Carol's password
        (int resetCode, string resetOut, _) = await RunCliAsync(
            ["users", "reset-password", "carol", "--database", Db.DatabasePath, "--password-stdin"],
            stdin: SecondPassword + Environment.NewLine,
            settingsStore: settingsStore);
        Assert.Equal(0, resetCode);
        Assert.Contains("Reset password for user 'Carol'.", resetOut, StringComparison.Ordinal);
        Assert.Null(await Db.AppUsers.AuthenticateAsync("Carol", StrongPassword));
        Assert.NotNull(await Db.AppUsers.AuthenticateAsync("Carol", SecondPassword));

        // 7. Delete Bob (now allowed because Carol remains)
        (int deleteBobCode, string deleteBobOut, _) = await RunCliAsync(
            ["users", "delete", "bob", "--database", Db.DatabasePath],
            settingsStore: settingsStore);
        Assert.Equal(0, deleteBobCode);
        Assert.Contains("Deleted user 'Bob'.", deleteBobOut, StringComparison.Ordinal);

        // 8. List shows only Carol; settings file was never created.
        (int finalListCode, string finalListOut, _) = await RunCliAsync(
            ["users", "list", "--database", Db.DatabasePath],
            settingsStore: settingsStore);
        Assert.Equal(0, finalListCode);
        Assert.Contains("Carol", finalListOut, StringComparison.Ordinal);
        Assert.DoesNotContain("Bob", finalListOut, StringComparison.Ordinal);
        Assert.False(File.Exists(settingsPath));
    }

    [Fact]
    public async Task RunAsync_UsersAdd_RedirectedStdinWithoutFlagOrMismatchedConfirmation_Fails()
    {
        (int redirectedCode, _, string redirectedErr) = await RunCliAsync(
            ["users", "add", "Alice", "--database", Db.DatabasePath],
            stdin: StrongPassword,
            isInputRedirected: true);
        Assert.Equal(1, redirectedCode);
        Assert.Contains("--password-stdin", redirectedErr, StringComparison.Ordinal);

        Queue<string> mismatched = new([StrongPassword, SecondPassword]);
        (int mismatchCode, _, string mismatchErr) = await RunCliAsync(
            ["users", "add", "Alice", "--database", Db.DatabasePath],
            isInputRedirected: false,
            interactivePasswordRead: () => mismatched.Dequeue());
        Assert.Equal(1, mismatchCode);
        Assert.Contains("Passwords do not match", mismatchErr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_ServeWithTrustProxy_ServesProxiedHttpsAndStopsGracefullyOnCancel()
    {
        await Db.AppUsers.CreateAsync("alice", SecondPassword);
        int port = FreePort.Reserve();

        using CancellationTokenSource shutdown = new();
        TaskCompletionSource<StandaloneWebServer> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using StringWriter output = new();
        using StringWriter error = new();

        Task<int> runTask = WebHostRunner.RunAsync(
            [
                "serve",
                "--database",
                Db.DatabasePath,
                "--bind",
                "127.0.0.1",
                "--port",
                port.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "--trust-proxy",
            ],
            TextReader.Null,
            output,
            error,
            isInputRedirected: true,
            onServerStarted: server => started.TrySetResult(server),
            cancellationToken: shutdown.Token);

        StandaloneWebServer server = await started.Task.WaitAsync(TimeSpan.FromSeconds(15));
        using HttpClient client = new(new HttpClientHandler { UseCookies = false })
        {
            BaseAddress = new Uri(server.Urls[0]),
        };

        using HttpRequestMessage request = new(HttpMethod.Get, "/api/auth/me");
        request.Headers.Add("X-Forwarded-Proto", "https");
        using HttpResponseMessage response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(
            "max-age=31536000",
            response.Headers.GetValues("Strict-Transport-Security").Single());

        await shutdown.CancelAsync();
        int exitCode = await runTask.WaitAsync(TimeSpan.FromSeconds(15));

        Assert.Equal(0, exitCode);
        string stdout = output.ToString();
        Assert.Contains("Inventory Manager Web listening on", stdout, StringComparison.Ordinal);
        Assert.Contains("Trusted reverse proxies: 127.0.0.1, ::1 (max hops: 1)", stdout, StringComparison.Ordinal);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public async Task RunAsync_ServeNonLoopbackPlainHttpWithoutProxy_WritesCleartextWarningToStderr()
    {
        await Db.AppUsers.CreateAsync("alice", SecondPassword);
        int port = FreePort.Reserve();

        using CancellationTokenSource shutdown = new();
        TaskCompletionSource<StandaloneWebServer> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using StringWriter output = new();
        using StringWriter error = new();

        Task<int> runTask = WebHostRunner.RunAsync(
            [
                "--database",
                Db.DatabasePath,
                "--bind",
                "0.0.0.0",
                "--port",
                port.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ],
            TextReader.Null,
            output,
            error,
            isInputRedirected: true,
            onServerStarted: server => started.TrySetResult(server),
            cancellationToken: shutdown.Token);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await shutdown.CancelAsync();
        int exitCode = await runTask.WaitAsync(TimeSpan.FromSeconds(15));

        Assert.Equal(0, exitCode);
        Assert.Contains("cleartext", error.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RunAsync_ServeNonLoopbackPlainHttpWithProxyTrust_WritesFirewallWarningToStderr()
    {
        await Db.AppUsers.CreateAsync("alice", SecondPassword);
        int port = FreePort.Reserve();

        using CancellationTokenSource shutdown = new();
        TaskCompletionSource<StandaloneWebServer> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using StringWriter output = new();
        using StringWriter error = new();

        Task<int> runTask = WebHostRunner.RunAsync(
            [
                "--database",
                Db.DatabasePath,
                "--bind",
                "0.0.0.0",
                "--port",
                port.ToString(CultureInfo.InvariantCulture),
                "--trust-proxy",
            ],
            TextReader.Null,
            output,
            error,
            isInputRedirected: true,
            onServerStarted: server => started.TrySetResult(server),
            cancellationToken: shutdown.Token);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await shutdown.CancelAsync();
        int exitCode = await runTask.WaitAsync(TimeSpan.FromSeconds(15));

        Assert.Equal(0, exitCode);
        Assert.Contains("firewall", error.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("--trust-proxy", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_WithoutDatabaseFlag_UsesLastDatabasePathFromWorkspaceSettings()
    {
        await Db.AppUsers.CreateAsync("alice", SecondPassword);
        string settingsPath = Path.Combine(Db.Directory, "saved-settings.json");
        JsonWorkspaceSettingsStore settingsStore = new(settingsPath);
        await settingsStore.SaveAsync(WorkspaceSettings.Empty with { LastDatabasePath = Db.DatabasePath });

        (int exitCode, string output, string error) = await RunCliAsync(
            ["users", "list"],
            settingsStore: settingsStore);

        Assert.Equal(0, exitCode);
        Assert.Contains("alice", output, StringComparison.Ordinal);
        Assert.Equal(string.Empty, error);
    }

    [Fact]
    public async Task RunAsync_ServeWithHttpsAndCert_ServesHttpsRequests()
    {
        await Db.AppUsers.CreateAsync("alice", SecondPassword);
        using TestCertificate certificate = TestCertificate.Create(Db.Directory);
        int port = FreePort.Reserve();

        string? previousPassword = Environment.GetEnvironmentVariable(
            InventoryWebServer.CertificatePasswordEnvironmentVariable);
        Environment.SetEnvironmentVariable(
            InventoryWebServer.CertificatePasswordEnvironmentVariable,
            TestCertificate.Password);

        try
        {
            using CancellationTokenSource shutdown = new();
            TaskCompletionSource<StandaloneWebServer> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using StringWriter output = new();
            using StringWriter error = new();

            Task<int> runTask = WebHostRunner.RunAsync(
                [
                    "serve",
                    "--database",
                    Db.DatabasePath,
                    "--bind",
                    "127.0.0.1",
                    "--port",
                    port.ToString(CultureInfo.InvariantCulture),
                    "--https",
                    "--cert",
                    certificate.Path,
                ],
                TextReader.Null,
                output,
                error,
                isInputRedirected: true,
                onServerStarted: server => started.TrySetResult(server),
                cancellationToken: shutdown.Token);

            StandaloneWebServer server = await started.Task.WaitAsync(TimeSpan.FromSeconds(15));

            using HttpClientHandler handler = new()
            {
                ServerCertificateCustomValidationCallback = (_, _, _, _) => true,
            };
            using HttpClient client = new(handler) { BaseAddress = new Uri(server.Urls[0]) };

            using HttpResponseMessage response = await client.GetAsync("/api/auth/me");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.True(response.Headers.Contains("Strict-Transport-Security"));

            await shutdown.CancelAsync();
            int exitCode = await runTask.WaitAsync(TimeSpan.FromSeconds(15));

            Assert.Equal(0, exitCode);
            Assert.Equal(string.Empty, error.ToString());
        }
        finally
        {
            Environment.SetEnvironmentVariable(
                InventoryWebServer.CertificatePasswordEnvironmentVariable,
                previousPassword);
        }
    }

    [Fact]
    public async Task RunAsync_UsersAdd_OverlongPasswordStdIn_RejectsWithoutReadingUnboundedInput()
    {
        using InfiniteCharReader reader = new('a', maxAllowedReads: PasswordRules.MaxLength + 2);
        using StringWriter output = new();
        using StringWriter error = new();

        int exitCode = await WebHostRunner.RunAsync(
            ["users", "add", "Alice", "--database", Db.DatabasePath, "--password-stdin"],
            reader,
            output,
            error,
            isInputRedirected: true);

        Assert.Equal(1, exitCode);
        Assert.Contains($"at most {PasswordRules.MaxLength}", error.ToString(), StringComparison.Ordinal);
        Assert.Equal(PasswordRules.MaxLength + 1, reader.CharsRead);
    }

    [Fact]
    public async Task RunAsync_UsersAdd_InvalidUserName_FailsBeforePromptingForPassword()
    {
        bool prompted = false;
        string tooLongName = new('a', NameRules.MaxUserNameLength + 1);

        (int exitCode, _, string error) = await RunCliAsync(
            ["users", "add", tooLongName, "--database", Db.DatabasePath],
            isInputRedirected: false,
            interactivePasswordRead: () =>
            {
                prompted = true;
                return SecondPassword;
            });

        Assert.Equal(1, exitCode);
        Assert.False(prompted);
        Assert.NotEmpty(error);
    }

    [Fact]
    public async Task RunAsync_UsersAdd_WhenCanceled_ReturnsExitCode130()
    {
        using CancellationTokenSource canceled = new();
        await canceled.CancelAsync();
        using StringReader input = new(SecondPassword);
        using StringWriter output = new();
        using StringWriter error = new();

        int exitCode = await WebHostRunner.RunAsync(
            ["users", "add", "Alice", "--database", Db.DatabasePath, "--password-stdin"],
            input,
            output,
            error,
            isInputRedirected: true,
            cancellationToken: canceled.Token);

        Assert.Equal(130, exitCode);
    }

    private sealed class InfiniteCharReader(char value, int maxAllowedReads) : TextReader
    {
        public int CharsRead { get; private set; }

        public override int Read(char[] buffer, int index, int count)
        {
            if (count <= 0)
            {
                return 0;
            }

            if (CharsRead >= maxAllowedReads)
            {
                throw new InvalidOperationException("Reader exceeded bounded character read limit.");
            }

            buffer[index] = value;
            CharsRead++;
            return 1;
        }

        public override ValueTask<int> ReadAsync(
            Memory<char> buffer,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (buffer.Length == 0)
            {
                return ValueTask.FromResult(0);
            }

            if (CharsRead >= maxAllowedReads)
            {
                throw new InvalidOperationException("Reader exceeded bounded character read limit.");
            }

            buffer.Span[0] = value;
            CharsRead++;
            return ValueTask.FromResult(1);
        }
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunCliAsync(
        IReadOnlyList<string> args,
        string? stdin = null,
        bool isInputRedirected = true,
        Func<string>? interactivePasswordRead = null,
        JsonWorkspaceSettingsStore? settingsStore = null)
    {
        using StringReader input = new(stdin ?? string.Empty);
        using StringWriter output = new();
        using StringWriter error = new();

        int exitCode = await WebHostRunner.RunAsync(
            args,
            input,
            output,
            error,
            isInputRedirected,
            settingsStoreOverride: settingsStore,
            interactivePasswordRead: interactivePasswordRead);

        return (exitCode, output.ToString(), error.ToString());
    }
}
