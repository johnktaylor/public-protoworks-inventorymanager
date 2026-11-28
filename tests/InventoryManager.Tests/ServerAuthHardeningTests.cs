using System.Net;
using InventoryManager.Core.Models;
using InventoryManager.Tests.Support;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Authentication hardening over the real server: HTTPS cookie names and HSTS,
/// session idle/absolute expiry with an injected clock, and per-client login
/// rate limiting.
/// </summary>
[Collection("Server tests")]
public sealed class ServerAuthHardeningTests : DatabaseTest
{
    private const string NewPassword = "another good password";

    [Fact]
    public async Task HttpsLogin_UsesTheHostPrefixedSecureCookie_AndHsts()
    {
        using TestCertificate certificate = TestCertificate.Create(Db.Directory);
        await using WebServerHarness harness = await StartHttpsAsync(certificate);

        HttpResponseMessage login = await harness.LoginAsync();

        await AssertStatusAsync(login, HttpStatusCode.NoContent);
        string setCookie = login.Headers.GetValues("Set-Cookie").Single();
        Assert.Contains("__Host-im_session=", setCookie, StringComparison.Ordinal);
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            "max-age=31536000",
            login.Headers.GetValues("Strict-Transport-Security").Single());

        HttpResponseMessage me = await harness.Client.GetAsync("/api/auth/me");
        await AssertStatusAsync(me, HttpStatusCode.OK);
        Assert.Equal(
            "max-age=31536000",
            me.Headers.GetValues("Strict-Transport-Security").Single());

        HttpResponseMessage logout = await harness.Client.PostAsync("/api/auth/logout", content: null);
        await AssertStatusAsync(logout, HttpStatusCode.NoContent);
        string deleteCookie = logout.Headers.GetValues("Set-Cookie").Single();
        Assert.Contains("__Host-im_session=", deleteCookie, StringComparison.Ordinal);
        Assert.Contains("secure", deleteCookie, StringComparison.OrdinalIgnoreCase);
        await AssertStatusAsync(await harness.Client.GetAsync("/api/auth/me"), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task HttpsChangePassword_UsesTheSecureCookieAndInvalidatesOtherSessions()
    {
        using TestCertificate certificate = TestCertificate.Create(Db.Directory);
        await using WebServerHarness harness = await StartHttpsAsync(certificate);
        await SignInAsync(harness);
        using HttpClient other = harness.CreateClient();
        await SignInAsync(harness, other);

        HttpResponseMessage wrongCurrent = await harness.Client.PostAsync(
            "/api/auth/change-password",
            WebServerHarness.JsonBody(new
            {
                currentPassword = "wrong password value",
                newPassword = NewPassword,
            }));
        await AssertStatusAsync(wrongCurrent, HttpStatusCode.Unauthorized);

        HttpResponseMessage policyFailure = await harness.Client.PostAsync(
            "/api/auth/change-password",
            WebServerHarness.JsonBody(new
            {
                currentPassword = harness.Password,
                newPassword = "short",
            }));
        await AssertStatusAsync(policyFailure, HttpStatusCode.BadRequest);

        HttpResponseMessage changed = await harness.Client.PostAsync(
            "/api/auth/change-password",
            WebServerHarness.JsonBody(new
            {
                currentPassword = harness.Password,
                newPassword = NewPassword,
            }));
        await AssertStatusAsync(changed, HttpStatusCode.NoContent);
        await AssertStatusAsync(await harness.Client.GetAsync("/api/auth/me"), HttpStatusCode.OK);
        await AssertStatusAsync(await other.GetAsync("/api/auth/me"), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SessionExpiresAfterTheIdleTimeout_AndActivitySlidesIt()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        Clock.Advance(TimeSpan.FromHours(7));
        await AssertStatusAsync(await harness.Client.GetAsync("/api/auth/me"), HttpStatusCode.OK);

        Clock.Advance(TimeSpan.FromHours(7));
        await AssertStatusAsync(await harness.Client.GetAsync("/api/auth/me"), HttpStatusCode.OK);

        Clock.Advance(TimeSpan.FromHours(8));
        await AssertStatusAsync(
            await harness.Client.GetAsync("/api/auth/me"),
            HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SessionExpiresAtTheAbsoluteLifetime_EvenWhenActive()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        // Keep the session active every seven hours so idle expiry cannot fire
        // first, then cross the seven-day absolute lifetime with a short step.
        for (int step = 0; step < 23; step++)
        {
            Clock.Advance(TimeSpan.FromHours(7));
            await AssertStatusAsync(await harness.Client.GetAsync("/api/auth/me"), HttpStatusCode.OK);
        }

        Clock.Advance(TimeSpan.FromHours(7));
        await AssertStatusAsync(
            await harness.Client.GetAsync("/api/auth/me"),
            HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task LoginRateLimit_IsPerClient_AndSuccessClearsOnlyThatClient()
    {
        await using WebServerHarness harness = await StartAsync(
            settings: new ServerSettings(
                Enabled: true,
                BindAddress: ServerSettings.AnyAddress,
                Port: 1));
        using HttpClient otherClient = harness.CreateClient(sourceAddress: "127.0.0.2");

        for (int attempt = 0; attempt < 10; attempt++)
        {
            await AssertStatusAsync(
                await otherClient.PostAsync(
                    "/api/auth/login",
                    WebServerHarness.JsonBody(new
                    {
                        userName = harness.UserName,
                        password = "wrong password value",
                    })),
                HttpStatusCode.Unauthorized);
        }

        await AssertStatusAsync(
            await otherClient.PostAsync(
                "/api/auth/login",
                WebServerHarness.JsonBody(new
                {
                    userName = harness.UserName,
                    password = "wrong password value",
                })),
            HttpStatusCode.TooManyRequests);

        for (int attempt = 0; attempt < 5; attempt++)
        {
            await AssertStatusAsync(
                await harness.LoginAsync(password: "wrong password value"),
                HttpStatusCode.Unauthorized);
        }

        // A success clears the first client's window only.
        await AssertStatusAsync(await harness.LoginAsync(), HttpStatusCode.NoContent);
        await AssertStatusAsync(
            await otherClient.PostAsync(
                "/api/auth/login",
                WebServerHarness.JsonBody(new
                {
                    userName = harness.UserName,
                    password = harness.Password,
                })),
            HttpStatusCode.TooManyRequests);

        for (int attempt = 0; attempt < 10; attempt++)
        {
            await AssertStatusAsync(
                await harness.LoginAsync(password: "wrong password value"),
                HttpStatusCode.Unauthorized);
        }

        // Once the window passes, the stale queue no longer blocks a new attempt.
        Clock.Advance(TimeSpan.FromMinutes(6));
        await AssertStatusAsync(
            await harness.LoginAsync(password: "wrong password value"),
            HttpStatusCode.Unauthorized);
    }

    private Task<WebServerHarness> StartAsync(ServerSettings? settings = null) =>
        WebServerHarness.StartAsync(
            Db,
            Clock,
            settings: settings ?? TestServerFactory.EnabledSettings(1));

    private Task<WebServerHarness> StartHttpsAsync(TestCertificate certificate) =>
        WebServerHarness.StartAsync(
            Db,
            Clock,
            settings: new ServerSettings(
                Enabled: true,
                BindAddress: ServerSettings.LoopbackAddress,
                Port: 1,
                UseHttps: true,
                CertificatePath: certificate.Path),
            trustAnyCertificate: true);

    private static async Task SignInAsync(WebServerHarness harness, HttpClient? client = null)
    {
        HttpResponseMessage response = client is null
            ? await harness.LoginAsync()
            : await client.PostAsync(
                "/api/auth/login",
                WebServerHarness.JsonBody(new
                {
                    userName = harness.UserName,
                    password = harness.Password,
                }));

        await AssertStatusAsync(response, HttpStatusCode.NoContent);
    }

    private static async Task AssertStatusAsync(
        HttpResponseMessage response,
        HttpStatusCode expected)
    {
        if (response.StatusCode == expected)
        {
            return;
        }

        string body = await response.Content.ReadAsStringAsync();
        Assert.Fail(
            $"Expected {(int)expected} {expected} but got " +
            $"{(int)response.StatusCode} {response.StatusCode}. Body: {body}");
    }
}
