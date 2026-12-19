using System.Net;
using System.Text;
using System.Text.Json;
using InventoryManager.Core.Domain;
using InventoryManager.Server;
using InventoryManager.Server.Security;
using InventoryManager.Tests.Support;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Standalone Kestrel server and opt-in reverse-proxy trust behaviour over real
/// temporary SQLite databases and real loopback HTTP/HTTPS connections.
/// </summary>
[Collection("Server tests")]
public sealed class StandaloneWebServerTests : DatabaseTest
{
    private const string UserName = "alice";
    private const string Password = "correct horse battery staple";

    [Fact]
    public void ProxyTrustOptions_Parse_AcceptsLoopbackIpsCidrsAndCommaSeparatedValues()
    {
        ProxyTrustOptions options = ProxyTrustOptions.Parse(
            ["loopback, 172.18.0.2", "172.17.0.0/16", "172.18.0.2"],
            forwardLimit: 2);

        Assert.Equal(2, options.ForwardLimit);
        Assert.Contains(IPAddress.Loopback, options.KnownProxies);
        Assert.Contains(IPAddress.IPv6Loopback, options.KnownProxies);
        Assert.Contains(IPAddress.Parse("172.18.0.2"), options.KnownProxies);
        Assert.Equal(3, options.KnownProxies.Count);
        Assert.Equal([IPNetwork.Parse("172.17.0.0/16")], options.KnownNetworks);
    }

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("::")]
    [InlineData("0.0.0.0/0")]
    [InlineData("::/0")]
    [InlineData("::ffff:0.0.0.0/96")]
    [InlineData("::/80")]
    [InlineData("192.168.1.5/24")]
    [InlineData("10.0.0.0/33")]
    [InlineData("fd00::/129")]
    [InlineData("not-an-ip")]
    [InlineData("")]
    [InlineData("127.0.0.1,")]
    public void ProxyTrustOptions_Parse_RejectsWildcardOrMalformedEntries(string entry) =>
        Assert.Throws<ArgumentException>(() => ProxyTrustOptions.Parse([entry]));

    [Fact]
    public void ProxyTrustOptions_Parse_NonZeroHostBits_EmitsSpecificMessage()
    {
        ArgumentException exception = Assert.Throws<ArgumentException>(
            () => ProxyTrustOptions.Parse(["192.168.1.5/24"]));

        Assert.Contains("Host bits must be zero", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ProxyTrustOptions_NormalizesIPv4MappedIPv6CidrsAndAcceptsIPv6Cidrs()
    {
        ProxyTrustOptions parsed = ProxyTrustOptions.Parse(
            ["::ffff:172.17.0.0/112", "fd00::/8"]);

        Assert.Equal(
            [IPNetwork.Parse("172.17.0.0/16"), IPNetwork.Parse("fd00::/8")],
            parsed.KnownNetworks);

        ProxyTrustOptions constructed = new(
            [],
            [new IPNetwork(IPAddress.Parse("::ffff:172.17.0.0"), 112), IPNetwork.Parse("fd00::/8")]);

        Assert.Equal(parsed, constructed);
        Assert.Equal(parsed.GetHashCode(), constructed.GetHashCode());

        Assert.Throws<ArgumentException>(() => new ProxyTrustOptions(
            [],
            [new IPNetwork(IPAddress.Parse("::ffff:0.0.0.0"), 96)]));
        Assert.Throws<ArgumentException>(() => new ProxyTrustOptions(
            [],
            [IPNetwork.Parse("::/80")]));
    }

    [Fact]
    public void ProxyTrustOptions_EqualityAndHashCode_AreOrderIndependentAndReflectElements()
    {
        ProxyTrustOptions first = ProxyTrustOptions.Parse(
            ["172.18.0.2", "10.0.0.1", "172.17.0.0/16", "fd00::/8"],
            forwardLimit: 2);
        ProxyTrustOptions reorderedWithDuplicates = ProxyTrustOptions.Parse(
            ["fd00::/8", "10.0.0.1", "::ffff:172.18.0.2", "::ffff:172.17.0.0/112", "10.0.0.1"],
            forwardLimit: 2);
        ProxyTrustOptions differentHops = ProxyTrustOptions.Parse(
            ["172.18.0.2", "10.0.0.1", "172.17.0.0/16", "fd00::/8"],
            forwardLimit: 3);
        ProxyTrustOptions differentElements = ProxyTrustOptions.Parse(
            ["172.18.0.9", "10.0.0.1", "172.17.0.0/16", "fd00::/8"],
            forwardLimit: 2);

        Assert.Equal(first, reorderedWithDuplicates);
        Assert.Equal(first.GetHashCode(), reorderedWithDuplicates.GetHashCode());
        Assert.NotEqual(first, differentHops);
        Assert.NotEqual(first, differentElements);
        Assert.NotEqual(first.GetHashCode(), differentElements.GetHashCode());
    }

    [Fact]
    public void ProxyTrustOptions_FormatSummary_AndReadOnlyCollections()
    {
        ProxyTrustOptions options = ProxyTrustOptions.Parse(
            ["127.0.0.1", "172.17.0.0/16"],
            forwardLimit: 2);

        Assert.Equal("127.0.0.1, 172.17.0.0/16 (max hops: 2)", options.FormatSummary());
        Assert.IsNotType<List<IPAddress>>(options.KnownProxies);
        Assert.IsNotType<List<IPNetwork>>(options.KnownNetworks);

        IList<IPAddress> proxiesList = Assert.IsType<IList<IPAddress>>(options.KnownProxies, exactMatch: false);
        IList<IPNetwork> networksList = Assert.IsType<IList<IPNetwork>>(options.KnownNetworks, exactMatch: false);
        Assert.Throws<NotSupportedException>(() => proxiesList.Add(IPAddress.Parse("10.0.0.1")));
        Assert.Throws<NotSupportedException>(() => networksList.Clear());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(11)]
    public void ProxyTrustOptions_RejectsOutOfRangeForwardLimit(int forwardLimit) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ProxyTrustOptions.Loopback(forwardLimit));

    [Fact]
    public void LoginRateLimiter_ClientKeyFor_CanonicalizesIPv4MappedAndIPv6Prefixes()
    {
        Assert.Equal("unknown", LoginRateLimiter.ClientKeyFor(null));
        Assert.Equal("203.0.113.10", LoginRateLimiter.ClientKeyFor(IPAddress.Parse("203.0.113.10")));
        Assert.Equal(
            LoginRateLimiter.ClientKeyFor(IPAddress.Parse("203.0.113.10")),
            LoginRateLimiter.ClientKeyFor(IPAddress.Parse("::ffff:203.0.113.10")));
        Assert.Equal("::1", LoginRateLimiter.ClientKeyFor(IPAddress.IPv6Loopback));
        Assert.Equal(
            "2001:db8:abcd:1234::/64",
            LoginRateLimiter.ClientKeyFor(IPAddress.Parse("2001:db8:abcd:1234::1")));
        Assert.Equal(
            LoginRateLimiter.ClientKeyFor(IPAddress.Parse("2001:db8:abcd:1234::1")),
            LoginRateLimiter.ClientKeyFor(IPAddress.Parse("2001:db8:abcd:1234::2")));
        Assert.NotEqual(
            LoginRateLimiter.ClientKeyFor(IPAddress.Parse("2001:db8:abcd:1234::1")),
            LoginRateLimiter.ClientKeyFor(IPAddress.Parse("2001:db8:abcd:1235::1")));
        Assert.Equal(
            "fe80::/64",
            LoginRateLimiter.ClientKeyFor(IPAddress.Parse("fe80::1%12")));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    public async Task StartAsync_WithInvalidPort_ThrowsArgumentOutOfRangeException(int port) =>
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => StandaloneWebServer.StartAsync(
            Db.DatabasePath,
            new StandaloneServerOptions(IPAddress.Loopback, port)));

    [Fact]
    public async Task StartAsync_WithNonexistentDatabase_ThrowsFileNotFoundWithoutCreatingFile()
    {
        string missingDbPath = Path.Combine(Db.Directory, "never-created.db");

        await Assert.ThrowsAsync<FileNotFoundException>(() => StandaloneWebServer.StartAsync(
            missingDbPath,
            new StandaloneServerOptions(IPAddress.Loopback, FreePort.Reserve())));

        Assert.False(File.Exists(missingDbPath));
    }

    [Fact]
    public async Task StartAsync_WithWrongHttpsCertificatePassword_ThrowsInvalidOperationException()
    {
        await Db.AppUsers.CreateAsync(UserName, Password);
        using TestCertificate certificate = TestCertificate.Create(Db.Directory);

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => StandaloneWebServer.StartAsync(
                Db.DatabasePath,
                new StandaloneServerOptions(
                    IPAddress.Loopback,
                    FreePort.Reserve(),
                    UseHttps: true,
                    CertificatePath: certificate.Path),
                certificatePassword: "wrong-certificate-password"));

        Assert.Contains("certificate could not be loaded", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StopAsync_AndDisposeAsync_AreIdempotentAndStopAcceptingRequests()
    {
        await Db.AppUsers.CreateAsync(UserName, Password);
        int port = FreePort.Reserve();

        StandaloneWebServer server = await StandaloneWebServer.StartAsync(
            Db.DatabasePath,
            new StandaloneServerOptions(IPAddress.Loopback, port));

        await server.StopAsync();
        await server.StopAsync();
        await server.DisposeAsync();
        await server.DisposeAsync();

        using HttpClient client = new() { BaseAddress = new Uri(server.Urls[0]) };
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync("/api/auth/me"));
    }

    [Fact]
    public async Task StartAsync_WithoutUsers_ThrowsInventoryRuleException()
    {
        StandaloneServerOptions options = new(IPAddress.Loopback, FreePort.Reserve());

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => StandaloneWebServer.StartAsync(Db.DatabasePath, options));

        Assert.Contains("Add at least one user", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartAsync_WithHttpsAndMissingCertificate_FailsCleanly()
    {
        await Db.AppUsers.CreateAsync(UserName, Password);

        await Assert.ThrowsAsync<InventoryRuleException>(() => StandaloneWebServer.StartAsync(
            Db.DatabasePath,
            new StandaloneServerOptions(IPAddress.Loopback, FreePort.Reserve(), UseHttps: true)));

        string missingPath = Path.Combine(Db.Directory, "does-not-exist.pfx");
        await Assert.ThrowsAsync<FileNotFoundException>(() => StandaloneWebServer.StartAsync(
            Db.DatabasePath,
            new StandaloneServerOptions(
                IPAddress.Loopback,
                FreePort.Reserve(),
                UseHttps: true,
                CertificatePath: missingPath)));
    }

    [Fact]
    public async Task StartAsync_WithHttpsCertificate_ServesHttpsRequests()
    {
        await Db.AppUsers.CreateAsync(UserName, Password);
        using TestCertificate certificate = TestCertificate.Create(Db.Directory);

        await using StandaloneWebServer server = await StandaloneWebServer.StartAsync(
            Db.DatabasePath,
            new StandaloneServerOptions(
                IPAddress.Loopback,
                FreePort.Reserve(),
                UseHttps: true,
                CertificatePath: certificate.Path),
            certificatePassword: TestCertificate.Password);

        using HttpClientHandler handler = new()
        {
            ServerCertificateCustomValidationCallback = (_, _, _, _) => true,
        };
        using HttpClient client = new(handler) { BaseAddress = new Uri(server.Urls[0]) };

        using HttpResponseMessage response = await PostLoginAsync(client, UserName, Password);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(response.Headers.Contains("Strict-Transport-Security"));
    }

    [Fact]
    public async Task WithoutProxyTrust_IgnoresForwardedProtoAndForwardedForHeaders()
    {
        await Db.AppUsers.CreateAsync(UserName, Password);
        int port = FreePort.Reserve();

        await using StandaloneWebServer server = await StandaloneWebServer.StartAsync(
            Db.DatabasePath,
            new StandaloneServerOptions(IPAddress.Loopback, port, ProxyTrust: null),
            new TestTimeProvider());

        using HttpClient client = new(new HttpClientHandler { UseCookies = false })
        {
            BaseAddress = new Uri(server.Urls[0]),
        };

        // Spoofed X-Forwarded-Proto: https must NOT produce HSTS or a __Host- Secure cookie.
        using HttpResponseMessage login = await PostLoginAsync(
            client,
            UserName,
            Password,
            forwardedFor: "203.0.113.10",
            forwardedProto: "https");

        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        Assert.False(login.Headers.Contains("Strict-Transport-Security"));
        string setCookie = login.Headers.GetValues("Set-Cookie").Single();
        Assert.StartsWith("im_session=", setCookie, StringComparison.Ordinal);
        Assert.DoesNotContain("secure", setCookie, StringComparison.OrdinalIgnoreCase);

        // Spoofed rotating X-Forwarded-For values must NOT bypass rate limiting.
        for (int attempt = 0; attempt < 10; attempt++)
        {
            using HttpResponseMessage failed = await PostLoginAsync(
                client,
                UserName,
                "wrong password attempt",
                forwardedFor: $"203.0.113.{attempt + 1}");
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }

        using HttpResponseMessage throttled = await PostLoginAsync(
            client,
            UserName,
            "wrong password attempt",
            forwardedFor: "203.0.113.200");
        Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);
    }

    [Fact]
    public async Task WithLoopbackProxyTrust_AppliesForwardedProtoForHstsAndSecureCookies()
    {
        await Db.AppUsers.CreateAsync(UserName, Password);
        int port = FreePort.Reserve();

        await using StandaloneWebServer server = await StandaloneWebServer.StartAsync(
            Db.DatabasePath,
            new StandaloneServerOptions(
                IPAddress.Loopback,
                port,
                ProxyTrust: ProxyTrustOptions.Loopback()));

        using HttpClient client = new(new HttpClientHandler { UseCookies = false })
        {
            BaseAddress = new Uri(server.Urls[0]),
        };

        using HttpResponseMessage login = await PostLoginAsync(
            client,
            UserName,
            Password,
            forwardedFor: "203.0.113.42",
            forwardedProto: "https");

        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        Assert.Equal(
            "max-age=31536000",
            login.Headers.GetValues("Strict-Transport-Security").Single());

        string setCookie = login.Headers.GetValues("Set-Cookie").Single();
        Assert.StartsWith("__Host-im_session=", setCookie, StringComparison.Ordinal);
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", setCookie, StringComparison.OrdinalIgnoreCase);

        string cookiePair = setCookie.Split(';', 2)[0];

        using HttpRequestMessage meRequest = new(HttpMethod.Get, "/api/auth/me");
        meRequest.Headers.Add("Cookie", cookiePair);
        meRequest.Headers.Add("X-Forwarded-Proto", "https");
        meRequest.Headers.Add("X-Forwarded-For", "203.0.113.42");

        using HttpResponseMessage meResponse = await client.SendAsync(meRequest);
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
        Assert.Equal(
            "max-age=31536000",
            meResponse.Headers.GetValues("Strict-Transport-Security").Single());

        using HttpRequestMessage logoutRequest = new(HttpMethod.Post, "/api/auth/logout");
        logoutRequest.Headers.Add("Cookie", cookiePair);
        logoutRequest.Headers.Add("X-Forwarded-Proto", "https");

        using HttpResponseMessage logoutResponse = await client.SendAsync(logoutRequest);
        Assert.Equal(HttpStatusCode.NoContent, logoutResponse.StatusCode);
        string deletedCookie = logoutResponse.Headers.GetValues("Set-Cookie").Single();
        Assert.StartsWith("__Host-im_session=", deletedCookie, StringComparison.Ordinal);
        Assert.Contains("secure", deletedCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WithLoopbackProxyTrust_RateLimitsPerForwardedClientAndRespectsForwardLimit()
    {
        await Db.AppUsers.CreateAsync(UserName, Password);
        int port = FreePort.Reserve();

        await using StandaloneWebServer server = await StandaloneWebServer.StartAsync(
            Db.DatabasePath,
            new StandaloneServerOptions(
                IPAddress.Loopback,
                port,
                ProxyTrust: ProxyTrustOptions.Loopback(forwardLimit: 1)),
            new TestTimeProvider());

        using HttpClient client = new(new HttpClientHandler { UseCookies = false })
        {
            BaseAddress = new Uri(server.Urls[0]),
        };

        // Exhaust the 10-attempt bucket for 203.0.113.10.
        for (int attempt = 0; attempt < 10; attempt++)
        {
            using HttpResponseMessage failed = await PostLoginAsync(
                client,
                UserName,
                "wrong password attempt",
                forwardedFor: "203.0.113.10");
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }

        // The 11th attempt from 203.0.113.10 is throttled.
        using HttpResponseMessage throttled = await PostLoginAsync(
            client,
            UserName,
            "wrong password attempt",
            forwardedFor: "203.0.113.10");
        Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);

        // Prepending a spoofed left-most IP must still resolve to 203.0.113.10 when ForwardLimit = 1.
        using HttpResponseMessage spoofedLeft = await PostLoginAsync(
            client,
            UserName,
            "wrong password attempt",
            forwardedFor: "198.51.100.99, 203.0.113.10");
        Assert.Equal(HttpStatusCode.TooManyRequests, spoofedLeft.StatusCode);

        // A genuinely different client IP still gets its own bucket and can sign in.
        using HttpResponseMessage otherClient = await PostLoginAsync(
            client,
            UserName,
            Password,
            forwardedFor: "203.0.113.20");
        Assert.Equal(HttpStatusCode.NoContent, otherClient.StatusCode);
    }

    [Fact]
    public async Task WithNonLoopbackProxyTrust_IgnoresForwardedHeadersFromUntrustedLoopbackPeer()
    {
        await Db.AppUsers.CreateAsync(UserName, Password);
        int port = FreePort.Reserve();

        // Only 10.0.0.5 is trusted; our test connection arrives from 127.0.0.1.
        await using StandaloneWebServer server = await StandaloneWebServer.StartAsync(
            Db.DatabasePath,
            new StandaloneServerOptions(
                IPAddress.Loopback,
                port,
                ProxyTrust: ProxyTrustOptions.Parse(["10.0.0.5"])));

        using HttpClient client = new(new HttpClientHandler { UseCookies = false })
        {
            BaseAddress = new Uri(server.Urls[0]),
        };

        using HttpResponseMessage login = await PostLoginAsync(
            client,
            UserName,
            Password,
            forwardedFor: "203.0.113.50",
            forwardedProto: "https");

        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        Assert.False(login.Headers.Contains("Strict-Transport-Security"));
        string setCookie = login.Headers.GetValues("Set-Cookie").Single();
        Assert.StartsWith("im_session=", setCookie, StringComparison.Ordinal);
        Assert.DoesNotContain("secure", setCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WithCidrProxyTrust_TrustsMatchingSubnet()
    {
        await Db.AppUsers.CreateAsync(UserName, Password);
        int port = FreePort.Reserve();

        await using StandaloneWebServer server = await StandaloneWebServer.StartAsync(
            Db.DatabasePath,
            new StandaloneServerOptions(
                IPAddress.Loopback,
                port,
                ProxyTrust: ProxyTrustOptions.Parse(["127.0.0.0/8"])));

        using HttpClient client = new(new HttpClientHandler { UseCookies = false })
        {
            BaseAddress = new Uri(server.Urls[0]),
        };

        using HttpResponseMessage login = await PostLoginAsync(
            client,
            UserName,
            Password,
            forwardedFor: "203.0.113.77",
            forwardedProto: "https");

        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        Assert.True(login.Headers.Contains("Strict-Transport-Security"));
        string setCookie = login.Headers.GetValues("Set-Cookie").Single();
        Assert.StartsWith("__Host-im_session=", setCookie, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithMultiHopProxyTrust_AppliesForwardLimitOfTwo()
    {
        await Db.AppUsers.CreateAsync(UserName, Password);
        int port = FreePort.Reserve();

        await using StandaloneWebServer server = await StandaloneWebServer.StartAsync(
            Db.DatabasePath,
            new StandaloneServerOptions(
                IPAddress.Loopback,
                port,
                ProxyTrust: ProxyTrustOptions.Parse(["loopback", "10.0.0.5"], forwardLimit: 2)),
            new TestTimeProvider());

        using HttpClient client = new(new HttpClientHandler { UseCookies = false })
        {
            BaseAddress = new Uri(server.Urls[0]),
        };

        // Two hops: 127.0.0.1 (trusted) -> 10.0.0.5 (trusted) -> 203.0.113.10 (client).
        for (int attempt = 0; attempt < 10; attempt++)
        {
            using HttpResponseMessage failed = await PostLoginAsync(
                client,
                UserName,
                "wrong password attempt",
                forwardedFor: "203.0.113.10, 10.0.0.5");
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }

        // Prepending a spoofed 3rd hop beyond ForwardLimit = 2 still resolves to 203.0.113.10.
        using HttpResponseMessage spoofedThirdHop = await PostLoginAsync(
            client,
            UserName,
            "wrong password attempt",
            forwardedFor: "198.51.100.99, 203.0.113.10, 10.0.0.5");
        Assert.Equal(HttpStatusCode.TooManyRequests, spoofedThirdHop.StatusCode);

        // A different client behind the same second hop still has its own bucket.
        using HttpResponseMessage otherClient = await PostLoginAsync(
            client,
            UserName,
            Password,
            forwardedFor: "203.0.113.20, 10.0.0.5");
        Assert.Equal(HttpStatusCode.NoContent, otherClient.StatusCode);
    }

    [Fact]
    public async Task WithLoopbackProxyTrust_RateLimiterCanonicalizesIPv4MappedAndIPv6Slash64()
    {
        await Db.AppUsers.CreateAsync(UserName, Password);
        int port = FreePort.Reserve();

        await using StandaloneWebServer server = await StandaloneWebServer.StartAsync(
            Db.DatabasePath,
            new StandaloneServerOptions(
                IPAddress.Loopback,
                port,
                ProxyTrust: ProxyTrustOptions.Loopback()),
            new TestTimeProvider());

        using HttpClient client = new(new HttpClientHandler { UseCookies = false })
        {
            BaseAddress = new Uri(server.Urls[0]),
        };

        // IPv4 and IPv4-mapped IPv6 share one rate-limit bucket.
        for (int attempt = 0; attempt < 5; attempt++)
        {
            using HttpResponseMessage ipv4Fail = await PostLoginAsync(
                client,
                UserName,
                "wrong password attempt",
                forwardedFor: "203.0.113.10");
            Assert.Equal(HttpStatusCode.Unauthorized, ipv4Fail.StatusCode);

            using HttpResponseMessage mappedFail = await PostLoginAsync(
                client,
                UserName,
                "wrong password attempt",
                forwardedFor: "::ffff:203.0.113.10");
            Assert.Equal(HttpStatusCode.Unauthorized, mappedFail.StatusCode);
        }

        using HttpResponseMessage mappedThrottled = await PostLoginAsync(
            client,
            UserName,
            "wrong password attempt",
            forwardedFor: "::ffff:203.0.113.10");
        Assert.Equal(HttpStatusCode.TooManyRequests, mappedThrottled.StatusCode);

        // Two IPv6 addresses in the same /64 share one bucket; a different /64 does not.
        for (int attempt = 0; attempt < 5; attempt++)
        {
            using HttpResponseMessage firstHostFail = await PostLoginAsync(
                client,
                UserName,
                "wrong password attempt",
                forwardedFor: "2001:db8:abcd:1234::1");
            Assert.Equal(HttpStatusCode.Unauthorized, firstHostFail.StatusCode);

            using HttpResponseMessage secondHostFail = await PostLoginAsync(
                client,
                UserName,
                "wrong password attempt",
                forwardedFor: "2001:db8:abcd:1234::2");
            Assert.Equal(HttpStatusCode.Unauthorized, secondHostFail.StatusCode);
        }

        using HttpResponseMessage samePrefixThrottled = await PostLoginAsync(
            client,
            UserName,
            "wrong password attempt",
            forwardedFor: "2001:db8:abcd:1234::99");
        Assert.Equal(HttpStatusCode.TooManyRequests, samePrefixThrottled.StatusCode);

        using HttpResponseMessage otherPrefixAllowed = await PostLoginAsync(
            client,
            UserName,
            Password,
            forwardedFor: "2001:db8:abcd:1235::1");
        Assert.Equal(HttpStatusCode.NoContent, otherPrefixAllowed.StatusCode);
    }

    private static async Task<HttpResponseMessage> PostLoginAsync(
        HttpClient client,
        string userName,
        string password,
        string? forwardedFor = null,
        string? forwardedProto = null)
    {
        string json = JsonSerializer.Serialize(new { userName, password });
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/auth/login")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

        if (forwardedFor is not null)
        {
            request.Headers.Add("X-Forwarded-For", forwardedFor);
        }

        if (forwardedProto is not null)
        {
            request.Headers.Add("X-Forwarded-Proto", forwardedProto);
        }

        return await client.SendAsync(request);
    }
}
