using System.Net;
using System.Text;
using System.Text.Json;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Tests.Support;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// End-to-end behaviour of the embedded web API over a real Kestrel server and
/// a real SQLite database: authentication and session rules, the documented
/// status codes, the tree and item operations, and the SPA fallback.
/// </summary>
[Collection("Server tests")]
public sealed class ServerApiTests : DatabaseTest
{
    private const string NewPassword = "another good password";

    [Fact]
    public async Task Login_WithValidCredentials_SetsAStrictHttpOnlySessionCookie_AndMeReturnsTheUser()
    {
        await using WebServerHarness harness = await StartAsync();

        HttpResponseMessage login = await harness.LoginAsync();

        await AssertStatusAsync(login, HttpStatusCode.NoContent);
        string setCookie = login.Headers.GetValues("Set-Cookie").Single();
        Assert.Contains("im_session=", setCookie, StringComparison.Ordinal);
        Assert.DoesNotContain("__Host-im_session=", setCookie, StringComparison.Ordinal);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secure", setCookie, StringComparison.OrdinalIgnoreCase);

        HttpResponseMessage me = await harness.Client.GetAsync("/api/auth/me");
        await AssertStatusAsync(me, HttpStatusCode.OK);
        MeResponse user = await JsonTestOptions.ReadAsync<MeResponse>(me);
        Assert.Equal(harness.UserName, user.UserName);
        Assert.NotEqual(Guid.Empty, user.Id);
    }

    [Fact]
    public async Task Login_WithAWrongPasswordOrAnUnknownUser_ReturnsTheSameGeneric401()
    {
        await using WebServerHarness harness = await StartAsync();

        HttpResponseMessage wrongPassword = await harness.LoginAsync(password: "wrong password value");
        HttpResponseMessage unknownUser = await harness.LoginAsync("nobody", "wrong password value");

        await AssertStatusAsync(wrongPassword, HttpStatusCode.Unauthorized);
        await AssertStatusAsync(unknownUser, HttpStatusCode.Unauthorized);

        ProblemResponse wrong = await JsonTestOptions.ReadAsync<ProblemResponse>(wrongPassword);
        ProblemResponse unknown = await JsonTestOptions.ReadAsync<ProblemResponse>(unknownUser);

        Assert.Equal(wrong.Detail, unknown.Detail);
        Assert.Equal("The user name or password is incorrect.", wrong.Detail);
        await AssertProblemContentTypeAsync(wrongPassword);
    }

    [Fact]
    public async Task Logout_ClearsTheSession_AndIsIdempotent()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage logout = await harness.Client.PostAsync("/api/auth/logout", content: null);
        await AssertStatusAsync(logout, HttpStatusCode.NoContent);
        await AssertStatusAsync(await harness.Client.GetAsync("/api/auth/me"), HttpStatusCode.Unauthorized);

        HttpResponseMessage secondLogout = await harness.Client.PostAsync("/api/auth/logout", content: null);
        await AssertStatusAsync(secondLogout, HttpStatusCode.NoContent);
    }

    [Theory]
    [InlineData("GET", "/api/auth/me")]
    [InlineData("GET", "/api/types")]
    [InlineData("PUT", "/api/database/profile")]
    [InlineData("PUT", "/api/database/virtual-grouping")]
    [InlineData("PUT", "/api/database/item-sort")]
    [InlineData("GET", "/api/containers")]
    [InlineData("GET", "/api/nodes/5d0b1a8e-0f6a-4f1e-9c3b-000000000002")]
    [InlineData("GET", "/api/containers/5d0b1a8e-0f6a-4f1e-9c3b-000000000002/children")]
    [InlineData("GET", "/api/containers/5d0b1a8e-0f6a-4f1e-9c3b-000000000002/children-view")]
    [InlineData("GET", "/api/containers/5d0b1a8e-0f6a-4f1e-9c3b-000000000002/path")]
    [InlineData("POST", "/api/containers")]
    [InlineData("PUT", "/api/containers/5d0b1a8e-0f6a-4f1e-9c3b-000000000002")]
    [InlineData("PUT", "/api/containers/5d0b1a8e-0f6a-4f1e-9c3b-000000000002/virtual-grouping")]
    [InlineData("PUT", "/api/containers/5d0b1a8e-0f6a-4f1e-9c3b-000000000002/item-sort")]
    [InlineData("DELETE", "/api/containers/5d0b1a8e-0f6a-4f1e-9c3b-000000000002?mode=cascade")]
    [InlineData("POST", "/api/items")]
    [InlineData("PUT", "/api/items/5d0b1a8e-0f6a-4f1e-9c3b-000000000002")]
    [InlineData("DELETE", "/api/items/5d0b1a8e-0f6a-4f1e-9c3b-000000000002")]
    [InlineData("POST", "/api/containers/5d0b1a8e-0f6a-4f1e-9c3b-000000000002/move")]
    [InlineData("POST", "/api/containers/5d0b1a8e-0f6a-4f1e-9c3b-000000000002/virtual-groups/move")]
    [InlineData("POST", "/api/containers/5d0b1a8e-0f6a-4f1e-9c3b-000000000002/duplicate")]
    [InlineData("POST", "/api/items/5d0b1a8e-0f6a-4f1e-9c3b-000000000002/move")]
    [InlineData("POST", "/api/items/5d0b1a8e-0f6a-4f1e-9c3b-000000000002/duplicate")]
    [InlineData("POST", "/api/auth/change-password")]
    public async Task ProtectedEndpoints_WithoutASession_Return401(string method, string path)
    {
        await using WebServerHarness harness = await StartAsync();

        using HttpRequestMessage request = new(new HttpMethod(method), path);
        if (method is "POST" or "PUT")
        {
            request.Content = WebServerHarness.JsonBody(new { });
        }

        HttpResponseMessage response = await harness.Client.SendAsync(request);

        await AssertStatusAsync(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ChangePassword_WithTheWrongCurrentPassword_Returns401_AndKeepsTheSession()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage response = await PostJsonAsync(
            harness,
            "/api/auth/change-password",
            new { currentPassword = "wrong password value", newPassword = NewPassword });

        await AssertStatusAsync(response, HttpStatusCode.Unauthorized);
        await AssertStatusAsync(await harness.Client.GetAsync("/api/auth/me"), HttpStatusCode.OK);
    }

    [Fact]
    public async Task ChangePassword_ReplacesThePassword_AndInvalidatesOtherSessions()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        using HttpClient otherSession = harness.CreateClient();
        await SignInAsync(harness, otherSession);

        HttpResponseMessage response = await PostJsonAsync(
            harness,
            "/api/auth/change-password",
            new { currentPassword = harness.Password, newPassword = NewPassword });

        await AssertStatusAsync(response, HttpStatusCode.NoContent);
        await AssertStatusAsync(await harness.Client.GetAsync("/api/auth/me"), HttpStatusCode.OK);
        await AssertStatusAsync(await otherSession.GetAsync("/api/auth/me"), HttpStatusCode.Unauthorized);

        using HttpClient oldPasswordClient = harness.CreateClient();
        await AssertStatusAsync(
            await oldPasswordClient.PostAsync(
                "/api/auth/login",
                WebServerHarness.JsonBody(new { userName = harness.UserName, password = harness.Password })),
            HttpStatusCode.Unauthorized);

        using HttpClient newPasswordClient = harness.CreateClient();
        await AssertStatusAsync(
            await newPasswordClient.PostAsync(
                "/api/auth/login",
                WebServerHarness.JsonBody(new { userName = harness.UserName, password = NewPassword })),
            HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task ChangePassword_WithANewPasswordBelowThePolicy_Returns400()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage response = await PostJsonAsync(
            harness,
            "/api/auth/change-password",
            new { currentPassword = harness.Password, newPassword = "short" });

        await AssertStatusAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task EachLogin_IssuesADistinctSessionToken()
    {
        await using WebServerHarness harness = await StartAsync();
        using HttpClient second = harness.CreateClient();

        HttpResponseMessage firstLogin = await harness.LoginAsync();
        HttpResponseMessage secondLogin = await second.PostAsync(
            "/api/auth/login",
            WebServerHarness.JsonBody(new
            {
                userName = harness.UserName,
                password = harness.Password,
            }));

        await AssertStatusAsync(firstLogin, HttpStatusCode.NoContent);
        await AssertStatusAsync(secondLogin, HttpStatusCode.NoContent);

        string firstCookie = firstLogin.Headers.GetValues("Set-Cookie").Single();
        string secondCookie = secondLogin.Headers.GetValues("Set-Cookie").Single();
        Assert.NotEqual(firstCookie, secondCookie);
    }

    [Fact]
    public async Task ACallerChosenCookieValue_IsRejected()
    {
        await using WebServerHarness harness = await StartAsync();
        using HttpClient client = harness.CreateClient();
        using HttpRequestMessage request = new(HttpMethod.Get, "/api/auth/me");
        request.Headers.Add("Cookie", "im_session=deadbeef");

        HttpResponseMessage response = await client.SendAsync(request);

        await AssertStatusAsync(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AStateChangingMove_RejectsANonJsonBody()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage response = await harness.Client.PostAsync(
            $"/api/containers/{box:D}/move",
            new StringContent(
                $$"""{"containerId":"{{ReservedContainers.UnallocatedId:D}}"}""",
                Encoding.UTF8,
                "text/plain"));

        await AssertStatusAsync(response, HttpStatusCode.UnsupportedMediaType);
        await AssertProblemContentTypeAsync(response);
    }

    [Theory]
    [InlineData("5d0b1a8e-0f6a-4f1e-9c3b-000000000001")]
    [InlineData("5d0b1a8e-0f6a-4f1e-9c3b-000000000002")]
    [InlineData("5d0b1a8e-0f6a-4f1e-9c3b-000000000003")]
    public async Task ReservedContainers_CannotBeDeleted(string id)
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage response =
            await harness.Client.DeleteAsync($"/api/containers/{id}?mode=cascade");

        await AssertStatusAsync(response, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(response);
    }

    [Theory]
    [InlineData(
        "5d0b1a8e-0f6a-4f1e-9c3b-000000000001",
        "5d0b1a8e-0f6a-4f1e-9c3b-000000000002")]
    [InlineData(
        "5d0b1a8e-0f6a-4f1e-9c3b-000000000002",
        "5d0b1a8e-0f6a-4f1e-9c3b-000000000003")]
    [InlineData(
        "5d0b1a8e-0f6a-4f1e-9c3b-000000000003",
        "5d0b1a8e-0f6a-4f1e-9c3b-000000000002")]
    public async Task ReservedContainers_CannotBeMoved(string sourceId, string targetId)
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage response = await PostJsonAsync(
            harness,
            $"/api/containers/{sourceId}/move",
            new { containerId = Guid.Parse(targetId) });

        await AssertStatusAsync(response, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(response);
    }

    [Fact]
    public async Task AnOrdinaryContainer_CannotBeMovedUnderRoot()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage response = await PostJsonAsync(
            harness,
            $"/api/containers/{box:D}/move",
            new { containerId = ReservedContainers.RootId });

        await AssertStatusAsync(response, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(response);
    }

    [Fact]
    public async Task AServerError_StillUsesProblemJson()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        await harness.Database.Workspace.CloseAsync();
        DeleteDatabaseFiles(harness.Database.DatabasePath);

        HttpResponseMessage response = await harness.Client.GetAsync("/api/types");

        await AssertStatusAsync(response, HttpStatusCode.InternalServerError);
        await AssertProblemContentTypeAsync(response);
    }

    [Fact]
    public async Task AMissingHashedAssetAndFavicon_Return404()
    {
        await using WebServerHarness harness = await StartAsync();

        HttpResponseMessage asset = await harness.Client.GetAsync("/assets/index-missing.js");
        HttpResponseMessage favicon = await harness.Client.GetAsync("/favicon.ico");

        await AssertStatusAsync(asset, HttpStatusCode.NotFound);
        await AssertStatusAsync(favicon, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ADeeplinkRequestedAsJson_Returns404()
    {
        await using WebServerHarness harness = await StartAsync();
        using HttpRequestMessage request = new(HttpMethod.Get, "/containers/anything");
        request.Headers.Accept.ParseAdd("application/json");

        HttpResponseMessage response = await harness.Client.SendAsync(request);

        await AssertStatusAsync(response, HttpStatusCode.NotFound);
        await AssertProblemContentTypeAsync(response);
    }

    [Fact]
    public async Task InvalidateUser_DropsThatUsersLiveSessions()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);
        Guid userId = (await harness.Users.ListAsync()).Single().Id;

        harness.Server.InvalidateUser(userId);

        await AssertStatusAsync(
            await harness.Client.GetAsync("/api/auth/me"),
            HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Login_AfterTenFailedAttempts_Returns429WithRetryAfter()
    {
        await using WebServerHarness harness = await StartAsync();

        for (int attempt = 0; attempt < 10; attempt++)
        {
            await AssertStatusAsync(
                await harness.LoginAsync(password: "wrong password value"),
                HttpStatusCode.Unauthorized);
        }

        HttpResponseMessage blocked = await harness.LoginAsync(password: "wrong password value");

        await AssertStatusAsync(blocked, HttpStatusCode.TooManyRequests);
        Assert.Equal("300", blocked.Headers.RetryAfter?.ToString());
    }

    [Fact]
    public async Task Login_WithAnUnknownJsonMember_Returns400()
    {
        await using WebServerHarness harness = await StartAsync();

        HttpResponseMessage response = await PostJsonAsync(
            harness,
            "/api/auth/login",
            new { userName = harness.UserName, password = harness.Password, extra = true });

        await AssertStatusAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task RequestsWithABodyThatIsNotJson_Return415()
    {
        await using WebServerHarness harness = await StartAsync();

        HttpResponseMessage response = await harness.Client.PostAsync(
            "/api/auth/login",
            new StringContent("{}", Encoding.UTF8, "text/plain"));

        await AssertStatusAsync(response, HttpStatusCode.UnsupportedMediaType);
        await AssertProblemContentTypeAsync(response);
    }

    [Fact]
    public async Task UnauthenticatedResponses_UseProblemJson()
    {
        await using WebServerHarness harness = await StartAsync();

        HttpResponseMessage response = await harness.Client.GetAsync("/api/types");

        await AssertStatusAsync(response, HttpStatusCode.Unauthorized);
        await AssertProblemContentTypeAsync(response);
    }

    [Fact]
    public async Task RequestsWhoseBodyExceeds64KiB_Return413()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        string oversizedName = new('a', 70 * 1024);
        HttpResponseMessage response = await PostJsonAsync(
            harness,
            "/api/containers",
            new { name = oversizedName, containerTypeId = TestInventory.BoxContainerTypeId });

        await AssertStatusAsync(response, HttpStatusCode.RequestEntityTooLarge);
        await AssertProblemContentTypeAsync(response);
    }

    [Fact]
    public async Task ApiResponses_CarryTheSecurityHeaders_AndNoServerHeader()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage response = await harness.Client.GetAsync("/api/types");

        await AssertStatusAsync(response, HttpStatusCode.OK);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        string csp = response.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("default-src 'self'", csp, StringComparison.Ordinal);
        Assert.Contains("style-src 'self'", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("'unsafe-inline'", csp, StringComparison.Ordinal);
        Assert.Contains("worker-src 'self'", csp, StringComparison.Ordinal);
        Assert.Contains("manifest-src 'self'", csp, StringComparison.Ordinal);
        Assert.Equal(
            "same-origin",
            response.Headers.GetValues("Cross-Origin-Resource-Policy").Single());
        Assert.Equal(
            "same-origin",
            response.Headers.GetValues("Cross-Origin-Opener-Policy").Single());
        Assert.False(response.Headers.Contains("Strict-Transport-Security"));
        Assert.False(response.Headers.Contains("Server"));
    }

    [Fact]
    public async Task ApiResponses_AreMarkedNoStore()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage success = await harness.Client.GetAsync("/api/types");
        HttpResponseMessage error = await harness.Client.GetAsync("/api/does-not-exist");

        Assert.Contains(
            "no-store",
            success.Headers.GetValues("Cache-Control").Single(),
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            "no-store",
            error.Headers.GetValues("Cache-Control").Single(),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Responses_DoNotEnableCors()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        using HttpRequestMessage request = new(HttpMethod.Get, "/api/types");
        request.Headers.Add("Origin", "http://evil.example");
        HttpResponseMessage response = await harness.Client.SendAsync(request);

        await AssertStatusAsync(response, HttpStatusCode.OK);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task UnknownApiEndpoint_WithASession_Returns404Problem()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage response = await harness.Client.GetAsync("/api/does-not-exist");

        await AssertStatusAsync(response, HttpStatusCode.NotFound);
        await AssertProblemContentTypeAsync(response);
        ProblemResponse problem = await JsonTestOptions.ReadAsync<ProblemResponse>(response);
        Assert.Equal("Not found", problem.Title);
    }

    [Fact]
    public async Task Types_ReturnTheSeededItemAndContainerCatalog()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage response = await harness.Client.GetAsync("/api/types");

        await AssertStatusAsync(response, HttpStatusCode.OK);
        TypesResponse types = await JsonTestOptions.ReadAsync<TypesResponse>(response);

        ItemTypeResponse canned = Assert.Single(
            types.ItemTypes,
            type => type.Name == "Canned Food");
        Assert.True(canned.IsBuiltIn);
        Assert.Equal("Food", canned.Kind);
        FieldDefinitionResponse brand = Assert.Single(
            canned.Fields,
            field => field.Name == "Brand");
        Assert.Equal("String", brand.FieldType);

        ContainerTypeResponse box = Assert.Single(
            types.ContainerTypes,
            type => type.Name == "Box");
        Assert.True(box.IsBuiltIn);
        Assert.Contains(box.Fields, field => field.Name == "Label");
    }

    [Fact]
    public async Task Containers_ExcludeRoot_AndIncludeTheMainContainerAndUnallocated()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage response = await harness.Client.GetAsync("/api/containers");

        await AssertStatusAsync(response, HttpStatusCode.OK);
        List<ContainerChoiceResponse> containers =
            await JsonTestOptions.ReadAsync<List<ContainerChoiceResponse>>(response);

        Assert.DoesNotContain(containers, container => container.Id == ReservedContainers.RootId);
        ContainerChoiceResponse main = Assert.Single(
            containers,
            container => container.Id == ReservedContainers.MainId);
        ContainerChoiceResponse unallocated = Assert.Single(
            containers,
            container => container.Id == ReservedContainers.UnallocatedId);
        Assert.Equal(ReservedContainers.MainName, main.Path);
        Assert.Equal(ReservedContainers.UnallocatedName, unallocated.Path);
        Assert.False(unallocated.CanEdit);
        Assert.False(unallocated.CanMove);
        Assert.False(main.CanDuplicate);
        Assert.False(unallocated.CanDuplicate);
    }

    [Fact]
    public async Task CanDuplicateFlags_ReflectReservedContainersOrdinaryContainersAndItems()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", box);
        Guid note = await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Note",
            TestInventory.ItemTypeId("Note"),
            box,
            0,
            null,
            null,
            [],
            NoteText: "hello"));
        Guid list = await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Checklist",
            TestInventory.ItemTypeId("List"),
            box,
            0,
            null,
            null,
            [],
            ListEntries: [new ItemListEntryInput(null, "Step 1", false)]));
        ItemAttachmentView attachment = await Db.Attachments.AddAsync(
            box,
            "plan.txt",
            "text/plain",
            new MemoryStream("payload"u8.ToArray()));

        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        Assert.False((await GetNodeAsync(harness, ReservedContainers.RootId)).CanDuplicate);
        Assert.False((await GetNodeAsync(harness, ReservedContainers.MainId)).CanDuplicate);
        Assert.False((await GetNodeAsync(harness, ReservedContainers.UnallocatedId)).CanDuplicate);
        Assert.True((await GetNodeAsync(harness, box)).CanDuplicate);
        Assert.True((await GetNodeAsync(harness, item)).CanDuplicate);
        Assert.True((await GetNodeAsync(harness, note)).CanDuplicate);
        Assert.True((await GetNodeAsync(harness, list)).CanDuplicate);
        Assert.True((await GetNodeAsync(harness, attachment.Id)).CanDuplicate);

        List<ContainerChoiceResponse> choices =
            await JsonTestOptions.ReadAsync<List<ContainerChoiceResponse>>(
                await harness.Client.GetAsync("/api/containers"));
        Assert.False(Assert.Single(choices, c => c.Id == ReservedContainers.MainId).CanDuplicate);
        Assert.False(Assert.Single(choices, c => c.Id == ReservedContainers.UnallocatedId).CanDuplicate);
        Assert.True(Assert.Single(choices, c => c.Id == box).CanDuplicate);

        List<NodeSummaryResponse> rootChildren =
            await JsonTestOptions.ReadAsync<List<NodeSummaryResponse>>(
                await harness.Client.GetAsync($"/api/containers/{ReservedContainers.RootId:D}/children"));
        Assert.False(Assert.Single(rootChildren, n => n.Id == ReservedContainers.MainId).CanDuplicate);
        Assert.False(Assert.Single(rootChildren, n => n.Id == ReservedContainers.UnallocatedId).CanDuplicate);

        List<NodeSummaryResponse> mainChildren =
            await JsonTestOptions.ReadAsync<List<NodeSummaryResponse>>(
                await harness.Client.GetAsync($"/api/containers/{ReservedContainers.MainId:D}/children"));
        Assert.True(Assert.Single(mainChildren, n => n.Id == box).CanDuplicate);

        List<NodeSummaryResponse> boxChildren =
            await JsonTestOptions.ReadAsync<List<NodeSummaryResponse>>(
                await harness.Client.GetAsync($"/api/containers/{box:D}/children"));
        Assert.All(boxChildren, child => Assert.True(child.CanDuplicate));
    }

    [Fact]
    public async Task NodePath_ExcludesRoot_AndIncludesTheNodeItself()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage boxPathResponse = await harness.Client.GetAsync($"/api/containers/{box:D}/path");
        await AssertStatusAsync(boxPathResponse, HttpStatusCode.OK);
        List<PathNodeResponse> boxPath =
            await JsonTestOptions.ReadAsync<List<PathNodeResponse>>(boxPathResponse);
        Assert.Equal(["Storage", "Box"], boxPath.Select(node => node.Name));

        HttpResponseMessage mainPathResponse =
            await harness.Client.GetAsync($"/api/containers/{ReservedContainers.MainId:D}/path");
        List<PathNodeResponse> mainPath =
            await JsonTestOptions.ReadAsync<List<PathNodeResponse>>(mainPathResponse);
        Assert.Equal(["Storage"], mainPath.Select(node => node.Name));

        HttpResponseMessage rootPathResponse =
            await harness.Client.GetAsync($"/api/containers/{ReservedContainers.RootId:D}/path");
        List<PathNodeResponse> rootPath =
            await JsonTestOptions.ReadAsync<List<PathNodeResponse>>(rootPathResponse);
        Assert.Empty(rootPath);
    }

    [Fact]
    public async Task UnknownIds_Return404OnNodeChildrenPathAndWrites()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);
        Guid unknown = Guid.NewGuid();

        await AssertStatusAsync(await harness.Client.GetAsync($"/api/nodes/{unknown:D}"), HttpStatusCode.NotFound);
        await AssertStatusAsync(
            await harness.Client.GetAsync($"/api/containers/{unknown:D}/children"),
            HttpStatusCode.NotFound);
        await AssertStatusAsync(
            await harness.Client.GetAsync($"/api/containers/{unknown:D}/path"),
            HttpStatusCode.NotFound);
        await AssertStatusAsync(
            await harness.Client.PutAsync(
                $"/api/containers/{unknown:D}",
                WebServerHarness.JsonBody(new
                {
                    name = "Missing",
                    containerTypeId = TestInventory.BoxContainerTypeId,
                })),
            HttpStatusCode.NotFound);
        await AssertStatusAsync(
            await harness.Client.DeleteAsync($"/api/containers/{unknown:D}?mode=cascade"),
            HttpStatusCode.NotFound);
        await AssertStatusAsync(
            await PostJsonAsync(harness, $"/api/items/{unknown:D}/move", new { containerId = ReservedContainers.MainId }),
            HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Container_CreateUpdateAndCascadeDelete_WorkThroughTheApi()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage created = await PostJsonAsync(
            harness,
            "/api/containers",
            new
            {
                name = "Crate",
                containerTypeId = TestInventory.BoxContainerTypeId,
                parentContainerId = ReservedContainers.MainId,
            });
        await AssertStatusAsync(created, HttpStatusCode.Created);
        Guid crateId = (await JsonTestOptions.ReadAsync<CreatedResponse>(created)).Id;
        Assert.Equal($"/api/nodes/{crateId:D}", created.Headers.Location?.OriginalString);

        HttpResponseMessage updated = await harness.Client.PutAsync(
            $"/api/containers/{crateId:D}",
            WebServerHarness.JsonBody(new
            {
                name = "Crate 2",
                containerTypeId = TestInventory.BoxContainerTypeId,
                parentContainerId = ReservedContainers.MainId,
            }));
        await AssertStatusAsync(updated, HttpStatusCode.NoContent);
        NodeResponse updatedNode = await GetNodeAsync(harness, crateId);
        Assert.Equal("Crate 2", updatedNode.Name);

        Guid child = await Db.AddContainerAsync("Child", crateId);
        Guid beans = await Db.AddItemAsync("Beans", crateId);

        HttpResponseMessage deleted =
            await harness.Client.DeleteAsync($"/api/containers/{crateId:D}?mode=cascade");
        await AssertStatusAsync(deleted, HttpStatusCode.OK);
        DeleteContainerResponse counts =
            await JsonTestOptions.ReadAsync<DeleteContainerResponse>(deleted);
        Assert.Equal(2, counts.DeletedContainers);
        Assert.Equal(1, counts.DeletedItems);
        Assert.Equal(0, counts.ReparentedContainers);
        Assert.Equal(0, counts.ReparentedItems);

        await AssertStatusAsync(await harness.Client.GetAsync($"/api/nodes/{child:D}"), HttpStatusCode.NotFound);
        await AssertStatusAsync(await harness.Client.GetAsync($"/api/nodes/{beans:D}"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Container_DeleteWithReparent_MovesDirectChildrenToUnallocated()
    {
        Guid parent = await Db.AddContainerAsync("Parent", ReservedContainers.MainId);
        Guid child = await Db.AddContainerAsync("Child", parent);
        Guid beans = await Db.AddItemAsync("Beans", parent);
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage response =
            await harness.Client.DeleteAsync($"/api/containers/{parent:D}?mode=reparent");

        await AssertStatusAsync(response, HttpStatusCode.OK);
        DeleteContainerResponse counts =
            await JsonTestOptions.ReadAsync<DeleteContainerResponse>(response);
        Assert.Equal(1, counts.DeletedContainers);
        Assert.Equal(1, counts.ReparentedContainers);
        Assert.Equal(1, counts.ReparentedItems);

        await AssertStatusAsync(await harness.Client.GetAsync($"/api/nodes/{parent:D}"), HttpStatusCode.NotFound);
        Assert.Equal(
            ReservedContainers.UnallocatedId,
            (await GetNodeAsync(harness, child)).ParentContainerId);
        Assert.Equal(
            ReservedContainers.UnallocatedId,
            (await GetNodeAsync(harness, beans)).ParentContainerId);
    }

    [Fact]
    public async Task Container_Move_RejectsASelfOrDescendantDestination()
    {
        Guid a = await Db.AddContainerAsync("A", ReservedContainers.MainId);
        Guid b = await Db.AddContainerAsync("B", a);
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        await AssertStatusAsync(
            await PostJsonAsync(harness, $"/api/containers/{a:D}/move", new { containerId = a }),
            HttpStatusCode.BadRequest);
        await AssertStatusAsync(
            await PostJsonAsync(harness, $"/api/containers/{a:D}/move", new { containerId = b }),
            HttpStatusCode.BadRequest);

        Assert.Equal(a, (await GetNodeAsync(harness, b)).ParentContainerId);
    }

    [Fact]
    public async Task Container_Move_ChangesOnlyTheMovedNodesParent()
    {
        Guid a = await Db.AddContainerAsync("A", ReservedContainers.MainId);
        Guid b = await Db.AddContainerAsync("B", ReservedContainers.MainId);
        Guid leaf = await Db.AddContainerAsync("Leaf", b);
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage response =
            await PostJsonAsync(harness, $"/api/containers/{b:D}/move", new { containerId = a });

        await AssertStatusAsync(response, HttpStatusCode.NoContent);
        Assert.Equal(a, (await GetNodeAsync(harness, b)).ParentContainerId);
        Assert.Equal(b, (await GetNodeAsync(harness, leaf)).ParentContainerId);
    }

    [Fact]
    public async Task Container_Update_WithAStaleExpectedUpdatedAt_Returns409()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage response = await harness.Client.PutAsync(
            $"/api/containers/{box:D}",
            WebServerHarness.JsonBody(new
            {
                name = "Renamed",
                containerTypeId = TestInventory.BoxContainerTypeId,
                parentContainerId = ReservedContainers.MainId,
                expectedUpdatedAt = DateTimeOffset.UnixEpoch,
            }));

        await AssertStatusAsync(response, HttpStatusCode.Conflict);
        await AssertProblemContentTypeAsync(response);
        Assert.Equal("Box", (await GetNodeAsync(harness, box)).Name);
    }

    [Fact]
    public async Task Container_Create_WithAnInvalidName_Returns400()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage response = await PostJsonAsync(
            harness,
            "/api/containers",
            new
            {
                name = "   ",
                containerTypeId = TestInventory.BoxContainerTypeId,
                parentContainerId = ReservedContainers.MainId,
            });

        await AssertStatusAsync(response, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(response);
        ProblemResponse problem = await JsonTestOptions.ReadAsync<ProblemResponse>(response);
        Assert.Contains("Name is required", problem.Detail);
    }

    [Fact]
    public async Task Item_CreateUpdateMoveAndDelete_WorkThroughTheApi()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", ReservedContainers.MainId);
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage created = await PostJsonAsync(
            harness,
            "/api/items",
            new
            {
                name = "Beans",
                itemTypeId = TestInventory.CannedFoodTypeId,
                containerId = box,
                quantity = 2.0,
                expiryDate = "2027-01-02",
                fieldValues = new[]
                {
                    new { fieldDefinitionId = TestInventory.BrandFieldId, textValue = "Acme" },
                },
            });
        await AssertStatusAsync(created, HttpStatusCode.Created);
        Guid itemId = (await JsonTestOptions.ReadAsync<CreatedResponse>(created)).Id;

        NodeResponse createdNode = await GetNodeAsync(harness, itemId);
        Assert.Equal("Item", createdNode.Kind);
        Assert.Equal(2.0, createdNode.Quantity);
        Assert.Equal(new DateOnly(2027, 1, 2), createdNode.ExpiryDate);
        Assert.Contains(createdNode.FieldValues, value => value.TextValue == "Acme");

        HttpResponseMessage updated = await harness.Client.PutAsync(
            $"/api/items/{itemId:D}",
            WebServerHarness.JsonBody(new
            {
                name = "Beans 2",
                itemTypeId = TestInventory.CannedFoodTypeId,
                containerId = box,
                quantity = 3.0,
                fieldValues = new[]
                {
                    new { fieldDefinitionId = TestInventory.BrandFieldId, textValue = "Acme" },
                },
            }));
        await AssertStatusAsync(updated, HttpStatusCode.NoContent);
        NodeResponse updatedNode = await GetNodeAsync(harness, itemId);
        Assert.Equal("Beans 2", updatedNode.Name);
        Assert.Equal(3.0, updatedNode.Quantity);

        HttpResponseMessage moved =
            await PostJsonAsync(harness, $"/api/items/{itemId:D}/move", new { containerId = shelf });
        await AssertStatusAsync(moved, HttpStatusCode.NoContent);
        Assert.Equal(shelf, (await GetNodeAsync(harness, itemId)).ParentContainerId);

        HttpResponseMessage deleted = await harness.Client.DeleteAsync($"/api/items/{itemId:D}");
        await AssertStatusAsync(deleted, HttpStatusCode.NoContent);
        await AssertStatusAsync(await harness.Client.GetAsync($"/api/nodes/{itemId:D}"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Item_UpdateWithoutAMinimumQuantity_PreservesTheStoredValue()
    {
        // The web update DTO carries no minimum, so the service must keep the
        // stored value rather than clear it.
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid itemId = await Db.AddItemAsync("Beans", box, quantity: 2, minimumQuantity: 7);
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage updated = await harness.Client.PutAsync(
            $"/api/items/{itemId:D}",
            WebServerHarness.JsonBody(new
            {
                name = "Beans 2",
                itemTypeId = TestInventory.CannedFoodTypeId,
                containerId = box,
                quantity = 3.0,
            }));
        await AssertStatusAsync(updated, HttpStatusCode.NoContent);

        NodeDetails stored = await Db.GetNodeAsync(itemId);
        Assert.Equal("Beans 2", stored.Name);
        Assert.Equal(3.0, stored.Quantity);
        Assert.Equal(7, stored.MinimumQuantity);
    }

    [Fact]
    public async Task NoteItem_UpdateKeepsNullAndClearsWithWhitespace()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        Guid noteId = await CreateItemAsync(
            harness,
            new
            {
                name = "Note",
                itemTypeId = TestInventory.ItemTypeId("Note"),
                containerId = box,
                quantity = 1.0,
                noteText = "first",
            });

        NodeResponse created = await GetNodeAsync(harness, noteId);
        Assert.Equal("Note", created.ItemKind);
        Assert.Equal("first", created.NoteText);

        await AssertStatusAsync(
            await UpdateItemAsync(harness, noteId, box, TestInventory.ItemTypeId("Note"), noteText: null),
            HttpStatusCode.NoContent);
        Assert.Equal("first", (await GetNodeAsync(harness, noteId)).NoteText);

        await AssertStatusAsync(
            await UpdateItemAsync(harness, noteId, box, TestInventory.ItemTypeId("Note"), noteText: "   "),
            HttpStatusCode.NoContent);
        Assert.Null((await GetNodeAsync(harness, noteId)).NoteText);
    }

    [Fact]
    public async Task ListItem_ReplacesEntriesInOrder_AndNullKeepsThem()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        Guid listId = await CreateItemAsync(
            harness,
            new
            {
                name = "Checklist",
                itemTypeId = TestInventory.ItemTypeId("List"),
                containerId = box,
                quantity = 1.0,
                listEntries = new[]
                {
                    new { text = "one", isChecked = false },
                    new { text = "two", isChecked = true },
                },
            });

        NodeResponse created = await GetNodeAsync(harness, listId);
        List<ListEntryResponse> createdEntries = Assert.IsType<List<ListEntryResponse>>(created.ListEntries);
        Assert.Equal(["one", "two"], createdEntries.Select(entry => entry.Text));
        Assert.True(createdEntries[1].IsChecked);

        HttpResponseMessage replaced = await harness.Client.PutAsync(
            $"/api/items/{listId:D}",
            WebServerHarness.JsonBody(new
            {
                name = "Checklist",
                itemTypeId = TestInventory.ItemTypeId("List"),
                containerId = box,
                quantity = 1.0,
                listEntries = new[]
                {
                    new { text = "three", isChecked = false },
                    new { text = "four", isChecked = true },
                },
            }));
        await AssertStatusAsync(replaced, HttpStatusCode.NoContent);
        NodeResponse afterReplace = await GetNodeAsync(harness, listId);
        Assert.Equal(
            ["three", "four"],
            Assert.IsType<List<ListEntryResponse>>(afterReplace.ListEntries).Select(entry => entry.Text));

        await AssertStatusAsync(
            await UpdateItemAsync(
                harness,
                listId,
                box,
                TestInventory.ItemTypeId("List"),
                listEntries: null),
            HttpStatusCode.NoContent);
        Assert.Equal(
            ["three", "four"],
            Assert.IsType<List<ListEntryResponse>>(
                (await GetNodeAsync(harness, listId)).ListEntries).Select(entry => entry.Text));
    }

    [Fact]
    public async Task AttachmentItem_IsMetadataOnly_AndCanBeMovedAndDeletedButNotPut()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", ReservedContainers.MainId);
        byte[] bytes = Encoding.UTF8.GetBytes("attachment payload");
        ItemAttachmentView attachment = await Db.Attachments.AddAsync(
            box,
            "plan.txt",
            "text/plain",
            new MemoryStream(bytes));
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        NodeResponse node = await GetNodeAsync(harness, attachment.Id);
        Assert.Equal("Attachment", node.ItemKind);
        Assert.NotNull(node.Attachment);
        Assert.Equal("plan.txt", node.Attachment.FileName);
        Assert.Equal(bytes.Length, node.Attachment.Length);
        Assert.Equal(ItemContentRules.ComputeSha256(bytes), node.Attachment.Sha256);

        HttpResponseMessage put = await harness.Client.PutAsync(
            $"/api/items/{attachment.Id:D}",
            WebServerHarness.JsonBody(new
            {
                name = "plan.txt",
                itemTypeId = TestInventory.ItemTypeId("Attachment"),
                containerId = box,
            }));
        await AssertStatusAsync(put, HttpStatusCode.BadRequest);

        HttpResponseMessage moved = await PostJsonAsync(
            harness,
            $"/api/items/{attachment.Id:D}/move",
            new { containerId = shelf });
        await AssertStatusAsync(moved, HttpStatusCode.NoContent);
        Assert.Equal(shelf, (await GetNodeAsync(harness, attachment.Id)).ParentContainerId);

        HttpResponseMessage deleted = await harness.Client.DeleteAsync($"/api/items/{attachment.Id:D}");
        await AssertStatusAsync(deleted, HttpStatusCode.NoContent);
        Assert.Null(await Db.Attachments.GetAsync(attachment.Id));
        await AssertStatusAsync(
            await harness.Client.GetAsync($"/api/nodes/{attachment.Id:D}"),
            HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Container_DuplicateWithEmptyBody_DeepCopiesSubtreeAndLeavesSourceUntouched()
    {
        Guid box = await Db.AddContainerAsync(
            "Toolkit",
            ReservedContainers.MainId,
            TestInventory.BoxContainerTypeId,
            [
                TestInventory.Text(TestInventory.BoxLabelFieldId, "A-01"),
                TestInventory.Number(TestInventory.BoxVolumeFieldId, 12.5),
            ]);
        Guid tray = await Db.AddContainerAsync("Tray", box, TestInventory.ShelfContainerTypeId);
        Guid battery = await Db.AddItemAsync(
            "Battery",
            tray,
            TestInventory.LightingTypeId,
            quantity: 4,
            maintenanceDate: new DateOnly(2027, 8, 1),
            fieldValues: [TestInventory.Text(TestInventory.LightingModelFieldId, "AA")],
            minimumQuantity: 2);
        Guid beans = await Db.AddItemAsync(
            "Beans",
            box,
            TestInventory.CannedFoodTypeId,
            quantity: 3,
            expiryDate: new DateOnly(2027, 5, 1),
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")],
            minimumQuantity: 1);
        Guid note = await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Setup Note",
            TestInventory.ItemTypeId("Note"),
            box,
            0,
            null,
            null,
            [],
            NoteText: "Keep dry"));
        Guid list = await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Checks",
            TestInventory.ItemTypeId("List"),
            box,
            0,
            null,
            null,
            [],
            ListEntries:
            [
                new ItemListEntryInput(null, "Inspect seal", true),
                new ItemListEntryInput(null, "Charge cells", false),
            ]));
        byte[] attachmentBytes = Encoding.UTF8.GetBytes("manual pdf bytes");
        ItemAttachmentView attachment = await Db.Attachments.AddAsync(
            box,
            "manual.txt",
            "text/plain",
            new MemoryStream(attachmentBytes));

        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage response =
            await harness.Client.PostAsync($"/api/containers/{box:D}/duplicate", content: null);

        await AssertStatusAsync(response, HttpStatusCode.Created);
        Guid copyId = (await JsonTestOptions.ReadAsync<CreatedResponse>(response)).Id;
        Assert.NotEqual(box, copyId);
        Assert.Equal($"/api/nodes/{copyId:D}", response.Headers.Location?.OriginalString);

        NodeResponse copiedBox = await GetNodeAsync(harness, copyId);
        Assert.Equal("Toolkit (copy)", copiedBox.Name);
        Assert.Equal(ReservedContainers.MainId, copiedBox.ParentContainerId);
        Assert.Equal(TestInventory.BoxContainerTypeId, copiedBox.TypeId);
        Assert.Contains(copiedBox.FieldValues, f => f.FieldDefinitionId == TestInventory.BoxLabelFieldId && f.TextValue == "A-01");
        Assert.Contains(copiedBox.FieldValues, f => f.FieldDefinitionId == TestInventory.BoxVolumeFieldId && f.NumberValue == 12.5);

        List<NodeSummaryResponse> copiedChildren =
            await JsonTestOptions.ReadAsync<List<NodeSummaryResponse>>(
                await harness.Client.GetAsync($"/api/containers/{copyId:D}/children"));
        Assert.Equal(5, copiedChildren.Count);

        NodeSummaryResponse copiedTraySummary = Assert.Single(copiedChildren, n => n.Kind == "Container" && n.Name == "Tray");
        Assert.NotEqual(tray, copiedTraySummary.Id);
        List<NodeSummaryResponse> copiedTrayChildren =
            await JsonTestOptions.ReadAsync<List<NodeSummaryResponse>>(
                await harness.Client.GetAsync($"/api/containers/{copiedTraySummary.Id:D}/children"));
        NodeSummaryResponse copiedBatterySummary = Assert.Single(copiedTrayChildren);
        Assert.NotEqual(battery, copiedBatterySummary.Id);
        NodeResponse copiedBattery = await GetNodeAsync(harness, copiedBatterySummary.Id);
        Assert.Equal("Battery", copiedBattery.Name);
        Assert.Equal(4, copiedBattery.Quantity);
        Assert.Equal(new DateOnly(2027, 8, 1), copiedBattery.MaintenanceDate);
        Assert.Contains(copiedBattery.FieldValues, f => f.FieldDefinitionId == TestInventory.LightingModelFieldId && f.TextValue == "AA");

        NodeSummaryResponse copiedBeansSummary = Assert.Single(copiedChildren, n => n.Name == "Beans");
        Assert.NotEqual(beans, copiedBeansSummary.Id);
        NodeResponse copiedBeans = await GetNodeAsync(harness, copiedBeansSummary.Id);
        Assert.Equal(3, copiedBeans.Quantity);
        Assert.Equal(new DateOnly(2027, 5, 1), copiedBeans.ExpiryDate);
        Assert.Contains(copiedBeans.FieldValues, f => f.FieldDefinitionId == TestInventory.BrandFieldId && f.TextValue == "Acme");

        NodeSummaryResponse copiedNoteSummary = Assert.Single(copiedChildren, n => n.Name == "Setup Note");
        Assert.NotEqual(note, copiedNoteSummary.Id);
        NodeResponse copiedNote = await GetNodeAsync(harness, copiedNoteSummary.Id);
        Assert.Equal("Keep dry", copiedNote.NoteText);

        NodeSummaryResponse copiedListSummary = Assert.Single(copiedChildren, n => n.Name == "Checks");
        Assert.NotEqual(list, copiedListSummary.Id);
        NodeResponse sourceList = await GetNodeAsync(harness, list);
        NodeResponse copiedList = await GetNodeAsync(harness, copiedListSummary.Id);
        Assert.NotNull(copiedList.ListEntries);
        Assert.NotNull(sourceList.ListEntries);
        Assert.Equal(["Inspect seal", "Charge cells"], copiedList.ListEntries.Select(e => e.Text));
        Assert.Equal([true, false], copiedList.ListEntries.Select(e => e.IsChecked));
        Assert.Empty(copiedList.ListEntries.Select(e => e.Id).Intersect(sourceList.ListEntries.Select(e => e.Id)));

        NodeSummaryResponse copiedAttachmentSummary = Assert.Single(copiedChildren, n => n.ItemKind == "Attachment");
        Assert.NotEqual(attachment.Id, copiedAttachmentSummary.Id);
        HttpResponseMessage copiedAttachmentRaw = await harness.Client.GetAsync($"/api/nodes/{copiedAttachmentSummary.Id:D}");
        await AssertStatusAsync(copiedAttachmentRaw, HttpStatusCode.OK);
        string copiedAttachmentJson = await copiedAttachmentRaw.Content.ReadAsStringAsync();
        Assert.DoesNotContain(Convert.ToBase64String(attachmentBytes), copiedAttachmentJson, StringComparison.Ordinal);
        NodeResponse copiedAttachment = await GetNodeAsync(harness, copiedAttachmentSummary.Id);
        Assert.NotNull(copiedAttachment.Attachment);
        Assert.Equal("manual.txt", copiedAttachment.Attachment.FileName);
        Assert.Equal(attachmentBytes.Length, copiedAttachment.Attachment.Length);
        Assert.Equal(ItemContentRules.ComputeSha256(attachmentBytes), copiedAttachment.Attachment.Sha256);

        using (ItemAttachmentContent content = await Db.Attachments.OpenReadAsync(copiedAttachmentSummary.Id))
        {
            using MemoryStream ms = new();
            await content.Content.CopyToAsync(ms);
            Assert.Equal(attachmentBytes, ms.ToArray());
        }

        // Source remains untouched.
        NodeResponse sourceBox = await GetNodeAsync(harness, box);
        Assert.Equal("Toolkit", sourceBox.Name);
        Assert.Equal(5, sourceBox.ChildCount);
        Assert.Equal("Tray", (await GetNodeAsync(harness, tray)).Name);
        Assert.Equal("Battery", (await GetNodeAsync(harness, battery)).Name);
    }

    [Fact]
    public async Task Container_Duplicate_SupportsExplicitNameEmptyObjectAndNullName()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage custom = await PostJsonAsync(
            harness,
            $"/api/containers/{box:D}/duplicate",
            new { name = "Custom Name" });
        await AssertStatusAsync(custom, HttpStatusCode.Created);
        Guid customId = (await JsonTestOptions.ReadAsync<CreatedResponse>(custom)).Id;
        Assert.Equal("Custom Name", (await GetNodeAsync(harness, customId)).Name);

        HttpResponseMessage emptyObject = await PostJsonAsync(
            harness,
            $"/api/containers/{box:D}/duplicate",
            new { });
        await AssertStatusAsync(emptyObject, HttpStatusCode.Created);
        Guid emptyObjectId = (await JsonTestOptions.ReadAsync<CreatedResponse>(emptyObject)).Id;
        Assert.Equal("Box (copy)", (await GetNodeAsync(harness, emptyObjectId)).Name);

        HttpResponseMessage nullName = await PostJsonAsync(
            harness,
            $"/api/containers/{box:D}/duplicate",
            new { name = (string?)null });
        await AssertStatusAsync(nullName, HttpStatusCode.Created);
        Guid nullNameId = (await JsonTestOptions.ReadAsync<CreatedResponse>(nullName)).Id;
        Assert.Equal("Box (copy)", (await GetNodeAsync(harness, nullNameId)).Name);

        HttpResponseMessage whitespaceName = await PostJsonAsync(
            harness,
            $"/api/containers/{box:D}/duplicate",
            new { name = "   " });
        await AssertStatusAsync(whitespaceName, HttpStatusCode.Created);
        Guid whitespaceNameId = (await JsonTestOptions.ReadAsync<CreatedResponse>(whitespaceName)).Id;
        Assert.Equal("Box (copy)", (await GetNodeAsync(harness, whitespaceNameId)).Name);
    }

    [Fact]
    public async Task Duplicate_WithChunkedTransferEncoding_HandlesValidNonJsonAndEmptyBodies()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", box);
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage validContainer = await PostChunkedAsync(
            harness,
            $"/api/containers/{box:D}/duplicate",
            """{"name":"Chunked Box"}""",
            "application/json");
        await AssertStatusAsync(validContainer, HttpStatusCode.Created);
        Guid containerCopyId = (await JsonTestOptions.ReadAsync<CreatedResponse>(validContainer)).Id;
        Assert.Equal("Chunked Box", (await GetNodeAsync(harness, containerCopyId)).Name);

        HttpResponseMessage validItem = await PostChunkedAsync(
            harness,
            $"/api/items/{item:D}/duplicate",
            """{"name":"Chunked Item"}""",
            "application/json");
        await AssertStatusAsync(validItem, HttpStatusCode.Created);
        Guid itemCopyId = (await JsonTestOptions.ReadAsync<CreatedResponse>(validItem)).Id;
        Assert.Equal("Chunked Item", (await GetNodeAsync(harness, itemCopyId)).Name);

        HttpResponseMessage nonJson = await PostChunkedAsync(
            harness,
            $"/api/containers/{box:D}/duplicate",
            "{}",
            "text/plain");
        await AssertStatusAsync(nonJson, HttpStatusCode.UnsupportedMediaType);
        await AssertProblemContentTypeAsync(nonJson);

        HttpResponseMessage emptyChunked = await PostChunkedAsync(
            harness,
            $"/api/items/{item:D}/duplicate",
            string.Empty,
            "application/json");
        await AssertStatusAsync(emptyChunked, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(emptyChunked);
    }

    [Theory]
    [InlineData("5d0b1a8e-0f6a-4f1e-9c3b-000000000001")]
    [InlineData("5d0b1a8e-0f6a-4f1e-9c3b-000000000002")]
    [InlineData("5d0b1a8e-0f6a-4f1e-9c3b-000000000003")]
    public async Task ReservedContainers_CannotBeDuplicated(string id)
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage response =
            await harness.Client.PostAsync($"/api/containers/{id}/duplicate", content: null);

        await AssertStatusAsync(response, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(response);
    }

    [Fact]
    public async Task Container_Duplicate_RejectsUnknownWrongKindNonJsonAndInvalidBodies()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", box);
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage unknown = await harness.Client.PostAsync(
            $"/api/containers/{Guid.NewGuid():D}/duplicate",
            content: null);
        await AssertStatusAsync(unknown, HttpStatusCode.NotFound);
        await AssertProblemContentTypeAsync(unknown);

        HttpResponseMessage wrongKind = await harness.Client.PostAsync(
            $"/api/containers/{item:D}/duplicate",
            content: null);
        await AssertStatusAsync(wrongKind, HttpStatusCode.NotFound);
        await AssertProblemContentTypeAsync(wrongKind);

        HttpResponseMessage nonJson = await harness.Client.PostAsync(
            $"/api/containers/{box:D}/duplicate",
            new StringContent("{}", Encoding.UTF8, "text/plain"));
        await AssertStatusAsync(nonJson, HttpStatusCode.UnsupportedMediaType);
        await AssertProblemContentTypeAsync(nonJson);

        HttpResponseMessage malformedJson = await harness.Client.PostAsync(
            $"/api/containers/{box:D}/duplicate",
            new StringContent("{", Encoding.UTF8, "application/json"));
        await AssertStatusAsync(malformedJson, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(malformedJson);

        HttpResponseMessage jsonNull = await harness.Client.PostAsync(
            $"/api/containers/{box:D}/duplicate",
            new StringContent("null", Encoding.UTF8, "application/json"));
        await AssertStatusAsync(jsonNull, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(jsonNull);

        HttpResponseMessage unknownMember = await PostJsonAsync(
            harness,
            $"/api/containers/{box:D}/duplicate",
            new { name = "Copy", extra = true });
        await AssertStatusAsync(unknownMember, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(unknownMember);

        HttpResponseMessage tooLong = await PostJsonAsync(
            harness,
            $"/api/containers/{box:D}/duplicate",
            new { name = new string('a', NameRules.MaxNodeNameLength + 1) });
        await AssertStatusAsync(tooLong, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(tooLong);

        HttpResponseMessage controlChar = await PostJsonAsync(
            harness,
            $"/api/containers/{box:D}/duplicate",
            new { name = "Bad\u0007Name" });
        await AssertStatusAsync(controlChar, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(controlChar);
    }

    [Fact]
    public async Task Item_Duplicate_CopiesOrdinaryNoteListAndAttachmentItemsAndSupportsCustomNames()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid beans = await Db.AddItemAsync(
            "Beans",
            box,
            TestInventory.CannedFoodTypeId,
            quantity: 4.5,
            expiryDate: new DateOnly(2027, 3, 15),
            maintenanceDate: new DateOnly(2027, 6, 1),
            fieldValues:
            [
                TestInventory.Text(TestInventory.BrandFieldId, "Acme"),
                TestInventory.Number(TestInventory.NetWeightFieldId, 0.4),
            ],
            minimumQuantity: 2);
        Guid note = await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Note",
            TestInventory.ItemTypeId("Note"),
            box,
            0,
            null,
            null,
            [],
            NoteText: "Line 1\nLine 2"));
        Guid list = await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Checklist",
            TestInventory.ItemTypeId("List"),
            box,
            0,
            null,
            null,
            [],
            ListEntries:
            [
                new ItemListEntryInput(null, "First", true),
                new ItemListEntryInput(null, "Second", false),
            ]));
        byte[] bytes = Encoding.UTF8.GetBytes("attachment payload");
        ItemAttachmentView attachment = await Db.Attachments.AddAsync(
            box,
            "plan.txt",
            "text/plain",
            new MemoryStream(bytes));

        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        // Ordinary item with empty body
        HttpResponseMessage beansCopyResp =
            await harness.Client.PostAsync($"/api/items/{beans:D}/duplicate", content: null);
        await AssertStatusAsync(beansCopyResp, HttpStatusCode.Created);
        Guid beansCopyId = (await JsonTestOptions.ReadAsync<CreatedResponse>(beansCopyResp)).Id;
        Assert.NotEqual(beans, beansCopyId);
        Assert.Equal($"/api/nodes/{beansCopyId:D}", beansCopyResp.Headers.Location?.OriginalString);

        NodeResponse beansCopy = await GetNodeAsync(harness, beansCopyId);
        Assert.Equal("Beans", beansCopy.Name);
        Assert.Equal(box, beansCopy.ParentContainerId);
        Assert.Equal(TestInventory.CannedFoodTypeId, beansCopy.TypeId);
        Assert.Equal(4.5, beansCopy.Quantity);
        Assert.Equal(new DateOnly(2027, 3, 15), beansCopy.ExpiryDate);
        Assert.Equal(new DateOnly(2027, 6, 1), beansCopy.MaintenanceDate);
        Assert.Contains(beansCopy.FieldValues, f => f.FieldDefinitionId == TestInventory.BrandFieldId && f.TextValue == "Acme");
        Assert.Contains(beansCopy.FieldValues, f => f.FieldDefinitionId == TestInventory.NetWeightFieldId && f.NumberValue == 0.4);
        Assert.Equal(2, (await Db.GetNodeAsync(beansCopyId)).MinimumQuantity);

        // Empty {} and explicit custom name
        HttpResponseMessage emptyObjResp =
            await PostJsonAsync(harness, $"/api/items/{beans:D}/duplicate", new { });
        await AssertStatusAsync(emptyObjResp, HttpStatusCode.Created);
        Guid emptyObjId = (await JsonTestOptions.ReadAsync<CreatedResponse>(emptyObjResp)).Id;
        Assert.Equal("Beans", (await GetNodeAsync(harness, emptyObjId)).Name);

        HttpResponseMessage customResp =
            await PostJsonAsync(harness, $"/api/items/{beans:D}/duplicate", new { name = "Custom Item" });
        await AssertStatusAsync(customResp, HttpStatusCode.Created);
        Guid customId = (await JsonTestOptions.ReadAsync<CreatedResponse>(customResp)).Id;
        Assert.Equal("Custom Item", (await GetNodeAsync(harness, customId)).Name);

        HttpResponseMessage whitespaceResp =
            await PostJsonAsync(harness, $"/api/items/{beans:D}/duplicate", new { name = "   " });
        await AssertStatusAsync(whitespaceResp, HttpStatusCode.Created);
        Guid whitespaceId = (await JsonTestOptions.ReadAsync<CreatedResponse>(whitespaceResp)).Id;
        Assert.Equal("Beans", (await GetNodeAsync(harness, whitespaceId)).Name);

        // Note item
        HttpResponseMessage noteCopyResp =
            await harness.Client.PostAsync($"/api/items/{note:D}/duplicate", content: null);
        await AssertStatusAsync(noteCopyResp, HttpStatusCode.Created);
        Guid noteCopyId = (await JsonTestOptions.ReadAsync<CreatedResponse>(noteCopyResp)).Id;
        NodeResponse noteCopy = await GetNodeAsync(harness, noteCopyId);
        Assert.Equal("Note", noteCopy.Name);
        Assert.Equal("Line 1\nLine 2", noteCopy.NoteText);

        // List item
        HttpResponseMessage listCopyResp =
            await harness.Client.PostAsync($"/api/items/{list:D}/duplicate", content: null);
        await AssertStatusAsync(listCopyResp, HttpStatusCode.Created);
        Guid listCopyId = (await JsonTestOptions.ReadAsync<CreatedResponse>(listCopyResp)).Id;
        NodeResponse sourceList = await GetNodeAsync(harness, list);
        NodeResponse listCopy = await GetNodeAsync(harness, listCopyId);
        Assert.Equal("Checklist", listCopy.Name);
        Assert.NotNull(sourceList.ListEntries);
        Assert.NotNull(listCopy.ListEntries);
        Assert.Equal(["First", "Second"], listCopy.ListEntries.Select(e => e.Text));
        Assert.Equal([true, false], listCopy.ListEntries.Select(e => e.IsChecked));
        Assert.Empty(listCopy.ListEntries.Select(e => e.Id).Intersect(sourceList.ListEntries.Select(e => e.Id)));

        // Attachment item (bytes copied server-side, metadata intact, no bytes leaked)
        HttpResponseMessage attachmentCopyResp =
            await harness.Client.PostAsync($"/api/items/{attachment.Id:D}/duplicate", content: null);
        await AssertStatusAsync(attachmentCopyResp, HttpStatusCode.Created);
        Guid attachmentCopyId = (await JsonTestOptions.ReadAsync<CreatedResponse>(attachmentCopyResp)).Id;
        Assert.NotEqual(attachment.Id, attachmentCopyId);
        HttpResponseMessage attachmentCopyGet = await harness.Client.GetAsync($"/api/nodes/{attachmentCopyId:D}");
        await AssertStatusAsync(attachmentCopyGet, HttpStatusCode.OK);
        string attachmentJson = await attachmentCopyGet.Content.ReadAsStringAsync();
        Assert.DoesNotContain(Convert.ToBase64String(bytes), attachmentJson, StringComparison.Ordinal);
        NodeResponse attachmentCopy = await GetNodeAsync(harness, attachmentCopyId);
        Assert.Equal("plan.txt", attachmentCopy.Name);
        Assert.NotNull(attachmentCopy.Attachment);
        Assert.Equal("plan.txt", attachmentCopy.Attachment.FileName);
        Assert.Equal("text/plain", attachmentCopy.Attachment.ContentType);
        Assert.Equal(bytes.Length, attachmentCopy.Attachment.Length);
        Assert.Equal(ItemContentRules.ComputeSha256(bytes), attachmentCopy.Attachment.Sha256);

        using (ItemAttachmentContent stored = await Db.Attachments.OpenReadAsync(attachmentCopyId))
        {
            using MemoryStream ms = new();
            await stored.Content.CopyToAsync(ms);
            Assert.Equal(bytes, ms.ToArray());
        }

        // Source item remains untouched
        Assert.Equal("Beans", (await GetNodeAsync(harness, beans)).Name);
        Assert.Equal("Note", (await GetNodeAsync(harness, note)).Name);
        Assert.Equal("Checklist", (await GetNodeAsync(harness, list)).Name);
        Assert.Equal("plan.txt", (await GetNodeAsync(harness, attachment.Id)).Name);
    }

    [Fact]
    public async Task Item_Duplicate_RejectsWhenContentHeadroomIsFull()
    {
        Guid noteBox = await Db.AddContainerAsync("NoteBox", ReservedContainers.MainId);
        Guid firstNote = Guid.Empty;
        for (int i = 0; i < ItemContentRules.MaxNoteItemsPerContainer; i++)
        {
            Guid id = await Db.Inventory.CreateItemAsync(new CreateItemRequest(
                $"Note {i}",
                TestInventory.ItemTypeId("Note"),
                noteBox,
                0,
                null,
                null,
                [],
                NoteText: "text"));
            if (i == 0)
            {
                firstNote = id;
            }
        }

        Guid listBox = await Db.AddContainerAsync("ListBox", ReservedContainers.MainId);
        Guid firstList = Guid.Empty;
        for (int i = 0; i < ItemContentRules.MaxListItemsPerContainer; i++)
        {
            Guid id = await Db.Inventory.CreateItemAsync(new CreateItemRequest(
                $"List {i}",
                TestInventory.ItemTypeId("List"),
                listBox,
                0,
                null,
                null,
                [],
                ListEntries: [new ItemListEntryInput(null, "step", false)]));
            if (i == 0)
            {
                firstList = id;
            }
        }

        Guid attachmentBox = await Db.AddContainerAsync("AttachmentBox", ReservedContainers.MainId);
        Guid firstAttachment = Guid.Empty;
        for (int i = 0; i < ItemContentRules.MaxAttachmentsPerContainer; i++)
        {
            ItemAttachmentView view = await Db.Attachments.AddAsync(
                attachmentBox,
                $"file-{i}.txt",
                "text/plain",
                new MemoryStream("x"u8.ToArray()));
            if (i == 0)
            {
                firstAttachment = view.Id;
            }
        }

        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage noteFull =
            await harness.Client.PostAsync($"/api/items/{firstNote:D}/duplicate", content: null);
        await AssertStatusAsync(noteFull, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(noteFull);

        HttpResponseMessage listFull =
            await harness.Client.PostAsync($"/api/items/{firstList:D}/duplicate", content: null);
        await AssertStatusAsync(listFull, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(listFull);

        HttpResponseMessage attachmentFull =
            await harness.Client.PostAsync($"/api/items/{firstAttachment:D}/duplicate", content: null);
        await AssertStatusAsync(attachmentFull, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(attachmentFull);
    }

    [Fact]
    public async Task Item_Duplicate_RejectsUnknownContainerIdNonJsonAndInvalidBodies()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid item = await Db.AddItemAsync("Beans", box);
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage unknown = await harness.Client.PostAsync(
            $"/api/items/{Guid.NewGuid():D}/duplicate",
            content: null);
        await AssertStatusAsync(unknown, HttpStatusCode.NotFound);
        await AssertProblemContentTypeAsync(unknown);

        HttpResponseMessage wrongKind = await harness.Client.PostAsync(
            $"/api/items/{box:D}/duplicate",
            content: null);
        await AssertStatusAsync(wrongKind, HttpStatusCode.NotFound);
        await AssertProblemContentTypeAsync(wrongKind);

        HttpResponseMessage nonJson = await harness.Client.PostAsync(
            $"/api/items/{item:D}/duplicate",
            new StringContent("{}", Encoding.UTF8, "text/plain"));
        await AssertStatusAsync(nonJson, HttpStatusCode.UnsupportedMediaType);
        await AssertProblemContentTypeAsync(nonJson);

        HttpResponseMessage malformedJson = await harness.Client.PostAsync(
            $"/api/items/{item:D}/duplicate",
            new StringContent("{", Encoding.UTF8, "application/json"));
        await AssertStatusAsync(malformedJson, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(malformedJson);

        HttpResponseMessage jsonNull = await harness.Client.PostAsync(
            $"/api/items/{item:D}/duplicate",
            new StringContent("null", Encoding.UTF8, "application/json"));
        await AssertStatusAsync(jsonNull, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(jsonNull);

        HttpResponseMessage unknownMember = await PostJsonAsync(
            harness,
            $"/api/items/{item:D}/duplicate",
            new { name = "Copy", extra = true });
        await AssertStatusAsync(unknownMember, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(unknownMember);

        HttpResponseMessage tooLong = await PostJsonAsync(
            harness,
            $"/api/items/{item:D}/duplicate",
            new { name = new string('a', NameRules.MaxNodeNameLength + 1) });
        await AssertStatusAsync(tooLong, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(tooLong);

        HttpResponseMessage controlChar = await PostJsonAsync(
            harness,
            $"/api/items/{item:D}/duplicate",
            new { name = "Bad\u0007Name" });
        await AssertStatusAsync(controlChar, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(controlChar);
    }

    [Fact]
    public async Task Children_ReturnContainersAndItems_AndAnItemHasNoChildrenEndpoint()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid child = await Db.AddContainerAsync("Child", box);
        Guid beans = await Db.AddItemAsync("Beans", box);
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage response = await harness.Client.GetAsync($"/api/containers/{box:D}/children");
        await AssertStatusAsync(response, HttpStatusCode.OK);
        List<NodeSummaryResponse> children =
            await JsonTestOptions.ReadAsync<List<NodeSummaryResponse>>(response);

        Assert.Equal(2, children.Count);
        Assert.Contains(children, node => node.Id == child && node.Kind == "Container");
        Assert.Contains(children, node => node.Id == beans && node.Kind == "Item");

        await AssertStatusAsync(
            await harness.Client.GetAsync($"/api/containers/{beans:D}/children"),
            HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task SpaFallback_ServesTheIndexForRootAndDeepLinks()
    {
        await using WebServerHarness harness = await StartAsync();
        bool built = File.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot", "index.html"));

        HttpResponseMessage root = await harness.Client.GetAsync("/");
        HttpResponseMessage deepLink = await harness.Client.GetAsync("/containers/anything/here");

        await AssertStatusAsync(root, HttpStatusCode.OK);
        await AssertStatusAsync(deepLink, HttpStatusCode.OK);
        Assert.Equal("text/html", root.Content.Headers.ContentType?.MediaType);
        Assert.Equal("text/html", deepLink.Content.Headers.ContentType?.MediaType);

        string rootBody = await root.Content.ReadAsStringAsync();
        string deepLinkBody = await deepLink.Content.ReadAsStringAsync();

        if (built)
        {
            Assert.Contains("<div id=\"root\">", rootBody, StringComparison.Ordinal);
            Assert.Equal(rootBody, deepLinkBody);
        }
        else
        {
            Assert.Contains("has not been built yet", rootBody, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task SpaFallback_DoesNotServeFilesOutsideTheWebRoot()
    {
        string secret = $"secret-{Guid.NewGuid():N}";
        string fileName = secret + ".txt";
        string secretPath = Path.Combine(AppContext.BaseDirectory, fileName);
        await File.WriteAllTextAsync(secretPath, secret);

        try
        {
            await using WebServerHarness harness = await StartAsync();

            HttpResponseMessage direct = await harness.Client.GetAsync("/" + fileName);
            HttpResponseMessage traversal = await harness.Client.GetAsync("/%2e%2e/" + fileName);

            Assert.DoesNotContain(secret, await direct.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            Assert.DoesNotContain(secret, await traversal.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(secretPath);
        }
    }

    [Fact]
    public async Task SpaFallback_WhenTheBuildIsMissing_ReturnsTheHelpfulPage()
    {
        string webRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        string backup = webRoot + "-backup-" + Guid.NewGuid().ToString("N");
        bool moved = false;

        if (Directory.Exists(webRoot))
        {
            Directory.Move(webRoot, backup);
            moved = true;
        }

        try
        {
            await using WebServerHarness harness = await StartAsync();

            HttpResponseMessage response = await harness.Client.GetAsync("/");

            await AssertStatusAsync(response, HttpStatusCode.OK);
            string body = await response.Content.ReadAsStringAsync();
            Assert.Contains("The web application has not been built yet", body, StringComparison.Ordinal);
        }
        finally
        {
            if (moved)
            {
                Directory.Move(backup, webRoot);
            }
        }
    }

    [Fact]
    public async Task PwaStaticAssets_ServeWithExpectedContentTypesAndCacheHeaders_WhenBuilt()
    {
        string webRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        string manifestPath = Path.Combine(webRoot, "manifest.webmanifest");
        if (!File.Exists(manifestPath))
        {
            return;
        }

        await using WebServerHarness harness = await StartAsync();

        HttpResponseMessage manifestResponse = await harness.Client.GetAsync("/manifest.webmanifest");
        await AssertStatusAsync(manifestResponse, HttpStatusCode.OK);
        Assert.Equal("application/manifest+json", manifestResponse.Content.Headers.ContentType?.MediaType);
        Assert.True(manifestResponse.Headers.CacheControl?.NoCache);
        using (JsonDocument manifestDoc = JsonDocument.Parse(await manifestResponse.Content.ReadAsStringAsync()))
        {
            Assert.Equal("standalone", manifestDoc.RootElement.GetProperty("display").GetString());
            Assert.Equal("/", manifestDoc.RootElement.GetProperty("start_url").GetString());
            Assert.True(manifestDoc.RootElement.GetProperty("icons").GetArrayLength() > 0);
        }

        HttpResponseMessage swResponse = await harness.Client.GetAsync("/sw.js");
        await AssertStatusAsync(swResponse, HttpStatusCode.OK);
        string? swMediaType = swResponse.Content.Headers.ContentType?.MediaType;
        Assert.True(
            swMediaType is "text/javascript" or "application/javascript",
            $"Expected JS media type but got '{swMediaType}'.");
        Assert.True(swResponse.Headers.CacheControl?.NoCache);
        Assert.Equal("/", swResponse.Headers.GetValues("Service-Worker-Allowed").Single());

        HttpResponseMessage iconResponse = await harness.Client.GetAsync("/icons/icon-192.png");
        await AssertStatusAsync(iconResponse, HttpStatusCode.OK);
        Assert.Equal("image/png", iconResponse.Content.Headers.ContentType?.MediaType);

        using HttpRequestMessage indexRequest = new(HttpMethod.Get, "/index.html");
        indexRequest.Headers.Accept.ParseAdd("*/*");
        HttpResponseMessage indexResponse = await harness.Client.SendAsync(indexRequest);
        await AssertStatusAsync(indexResponse, HttpStatusCode.OK);
        Assert.Equal("text/html", indexResponse.Content.Headers.ContentType?.MediaType);
        Assert.True(indexResponse.Headers.CacheControl?.NoCache);

        string assetsDir = Path.Combine(webRoot, "assets");
        string? assetFile = Directory.Exists(assetsDir)
            ? Directory.EnumerateFiles(assetsDir).Select(Path.GetFileName).FirstOrDefault()
            : null;
        Assert.NotNull(assetFile);

        HttpResponseMessage assetResponse = await harness.Client.GetAsync($"/assets/{assetFile}");
        await AssertStatusAsync(assetResponse, HttpStatusCode.OK);
        string assetCacheControl = string.Join(", ", assetResponse.Headers.GetValues("Cache-Control"));
        Assert.Contains("max-age=31536000", assetCacheControl, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("immutable", assetCacheControl, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetTypes_ReturnsProfilesDefaultProfileKeyAndTypeProfileKeys()
    {
        Guid customItemTypeId = await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            null,
            "Custom Sensor",
            ItemKind.Equipment,
            []));

        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage response = await harness.Client.GetAsync("/api/types");
        await AssertStatusAsync(response, HttpStatusCode.OK);
        TypesResponse payload = await JsonTestOptions.ReadAsync<TypesResponse>(response);

        Assert.Equal(BuiltInTypes.DefaultProfileKey, payload.DefaultProfileKey);
        Assert.Equal(
            [
                "electronics-workshop",
                "electricians-storeroom",
                "plumbers-storeroom",
                "metalworking-fabrication",
                "woodworking-carpentry",
                "builders-construction",
                "plasterers-drylining",
                "painters-decorators",
                "glazing-fenestration",
                "horticulture-landscaping",
                "automotive-mechanics",
                "machinists-precision-engineering",
                "videography-photography",
                "pest-control",
                "product-reviewers",
                "small-retailer",
                "home-small-office",
                "tailors-seamstresses",
                "drones-uavs-submersibles",
                "emergency-preparation",
            ],
            payload.Profiles.Select(profile => profile.Key).ToArray());

        ItemTypeResponse resistors = Assert.Single(payload.ItemTypes, type => type.Name == "Resistors");
        Assert.Equal(["electronics-workshop"], resistors.ProfileKeys);

        ItemTypeResponse custom = Assert.Single(payload.ItemTypes, type => type.Id == customItemTypeId);
        Assert.Empty(custom.ProfileKeys);

        ContainerTypeResponse box = Assert.Single(payload.ContainerTypes, type => type.Name == "Box");
        Assert.Contains("emergency-preparation", box.ProfileKeys);
        Assert.Contains("electronics-workshop", box.ProfileKeys);
        Assert.Contains("pest-control", box.ProfileKeys);
        Assert.Contains("videography-photography", box.ProfileKeys);
        Assert.Contains("product-reviewers", box.ProfileKeys);
        Assert.Contains("small-retailer", box.ProfileKeys);
        Assert.Contains("home-small-office", box.ProfileKeys);
        Assert.Contains("tailors-seamstresses", box.ProfileKeys);
        Assert.Contains("drones-uavs-submersibles", box.ProfileKeys);
    }

    [Fact]
    public async Task UpdateDatabaseProfile_PersistsDefaultProfileAndRejectsUnknownProfileOrUnknownMembers()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage update = await harness.Client.PutAsync(
            "/api/database/profile",
            WebServerHarness.JsonBody(new { profileKey = "electronics-workshop" }));
        await AssertStatusAsync(update, HttpStatusCode.OK);
        DatabaseProfileResponse updated = await JsonTestOptions.ReadAsync<DatabaseProfileResponse>(update);
        Assert.Equal("electronics-workshop", updated.DefaultProfileKey);

        HttpResponseMessage typesResponse = await harness.Client.GetAsync("/api/types");
        await AssertStatusAsync(typesResponse, HttpStatusCode.OK);
        TypesResponse types = await JsonTestOptions.ReadAsync<TypesResponse>(typesResponse);
        Assert.Equal("electronics-workshop", types.DefaultProfileKey);
        Assert.Equal("electronics-workshop", await Db.Profiles.GetDefaultProfileKeyAsync());

        HttpResponseMessage unknownProfile = await harness.Client.PutAsync(
            "/api/database/profile",
            WebServerHarness.JsonBody(new { profileKey = "unknown-profile" }));
        await AssertStatusAsync(unknownProfile, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(unknownProfile);

        HttpResponseMessage unknownMember = await harness.Client.PutAsync(
            "/api/database/profile",
            WebServerHarness.JsonBody(new { profileKey = "woodworking-carpentry", extra = true }));
        await AssertStatusAsync(unknownMember, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(unknownMember);

        Assert.Equal("electronics-workshop", await Db.Profiles.GetDefaultProfileKeyAsync());
    }

    [Fact]
    public async Task RemovedExternalProfile_IsReportedByGetTypesAndCanBeSwitchedViaPut()
    {
        await Db.ExecuteSqlInterpolatedAsync(
            $"UPDATE DatabaseSettings SET DefaultProfileKey = {"removed-lab"} WHERE Id = {DatabaseSettings.SingletonId};");

        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage typesResponse = await harness.Client.GetAsync("/api/types");
        await AssertStatusAsync(typesResponse, HttpStatusCode.OK);
        TypesResponse types = await JsonTestOptions.ReadAsync<TypesResponse>(typesResponse);
        Assert.Equal("removed-lab", types.DefaultProfileKey);
        Assert.Equal(20, types.Profiles.Count);

        HttpResponseMessage switchResponse = await harness.Client.PutAsync(
            "/api/database/profile",
            WebServerHarness.JsonBody(new { profileKey = "electronics-workshop" }));
        await AssertStatusAsync(switchResponse, HttpStatusCode.OK);
        DatabaseProfileResponse updated = await JsonTestOptions.ReadAsync<DatabaseProfileResponse>(switchResponse);
        Assert.Equal("electronics-workshop", updated.DefaultProfileKey);
        Assert.Equal("electronics-workshop", await Db.Profiles.GetDefaultProfileKeyAsync());
    }

    [Fact]
    public async Task GetTypes_ReturnsVirtualGroupingEnabledFlag_FalseByDefaultAndTrueWhenEnabled()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage initialResponse = await harness.Client.GetAsync("/api/types");
        await AssertStatusAsync(initialResponse, HttpStatusCode.OK);
        TypesResponse initialTypes = await JsonTestOptions.ReadAsync<TypesResponse>(initialResponse);
        Assert.False(initialTypes.VirtualGroupingEnabled);

        await Db.VirtualGrouping.SetGlobalEnabledAsync(true);

        HttpResponseMessage updatedResponse = await harness.Client.GetAsync("/api/types");
        await AssertStatusAsync(updatedResponse, HttpStatusCode.OK);
        TypesResponse updatedTypes = await JsonTestOptions.ReadAsync<TypesResponse>(updatedResponse);
        Assert.True(updatedTypes.VirtualGroupingEnabled);
    }

    [Fact]
    public async Task UpdateDatabaseVirtualGrouping_TogglesGlobalSettingAndRejectsInvalidBodies()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage enable = await harness.Client.PutAsync(
            "/api/database/virtual-grouping",
            WebServerHarness.JsonBody(new { enabled = true }));
        await AssertStatusAsync(enable, HttpStatusCode.OK);
        DatabaseVirtualGroupingResponse enabledBody =
            await JsonTestOptions.ReadAsync<DatabaseVirtualGroupingResponse>(enable);
        Assert.True(enabledBody.VirtualGroupingEnabled);
        Assert.True(await Db.VirtualGrouping.GetGlobalEnabledAsync());

        HttpResponseMessage disable = await harness.Client.PutAsync(
            "/api/database/virtual-grouping",
            WebServerHarness.JsonBody(new { enabled = false }));
        await AssertStatusAsync(disable, HttpStatusCode.OK);
        DatabaseVirtualGroupingResponse disabledBody =
            await JsonTestOptions.ReadAsync<DatabaseVirtualGroupingResponse>(disable);
        Assert.False(disabledBody.VirtualGroupingEnabled);
        Assert.False(await Db.VirtualGrouping.GetGlobalEnabledAsync());

        HttpResponseMessage missingEnabled = await harness.Client.PutAsync(
            "/api/database/virtual-grouping",
            WebServerHarness.JsonBody(new { }));
        await AssertStatusAsync(missingEnabled, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(missingEnabled);

        HttpResponseMessage nullEnabled = await harness.Client.PutAsync(
            "/api/database/virtual-grouping",
            WebServerHarness.JsonBody(new { enabled = (bool?)null }));
        await AssertStatusAsync(nullEnabled, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(nullEnabled);

        HttpResponseMessage unknownMember = await harness.Client.PutAsync(
            "/api/database/virtual-grouping",
            WebServerHarness.JsonBody(new { enabled = true, extra = 1 }));
        await AssertStatusAsync(unknownMember, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(unknownMember);
    }

    [Fact]
    public async Task UpdateContainerVirtualGrouping_UpdatesModeAndValidatesTargetAndPayload()
    {
        Guid boxId = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage enabled = await harness.Client.PutAsync(
            $"/api/containers/{boxId:D}/virtual-grouping",
            WebServerHarness.JsonBody(new { mode = "Enabled" }));
        await AssertStatusAsync(enabled, HttpStatusCode.NoContent);
        Assert.Equal(VirtualGroupingMode.Enabled, (await GetNodeAsync(harness, boxId)).VirtualGroupingMode);

        HttpResponseMessage disabled = await harness.Client.PutAsync(
            $"/api/containers/{boxId:D}/virtual-grouping",
            WebServerHarness.JsonBody(new { mode = "Disabled" }));
        await AssertStatusAsync(disabled, HttpStatusCode.NoContent);
        Assert.Equal(VirtualGroupingMode.Disabled, (await GetNodeAsync(harness, boxId)).VirtualGroupingMode);

        HttpResponseMessage missingMode = await harness.Client.PutAsync(
            $"/api/containers/{boxId:D}/virtual-grouping",
            WebServerHarness.JsonBody(new { }));
        await AssertStatusAsync(missingMode, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(missingMode);

        HttpResponseMessage invalidMode = await harness.Client.PutAsync(
            $"/api/containers/{boxId:D}/virtual-grouping",
            WebServerHarness.JsonBody(new { mode = "Bogus" }));
        await AssertStatusAsync(invalidMode, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(invalidMode);

        HttpResponseMessage root = await harness.Client.PutAsync(
            $"/api/containers/{ReservedContainers.RootId:D}/virtual-grouping",
            WebServerHarness.JsonBody(new { mode = "Enabled" }));
        await AssertStatusAsync(root, HttpStatusCode.BadRequest);
        await AssertProblemContentTypeAsync(root);

        HttpResponseMessage unknown = await harness.Client.PutAsync(
            $"/api/containers/{Guid.NewGuid():D}/virtual-grouping",
            WebServerHarness.JsonBody(new { mode = "Enabled" }));
        await AssertStatusAsync(unknown, HttpStatusCode.NotFound);
        await AssertProblemContentTypeAsync(unknown);
    }

    [Fact]
    public async Task ChildrenView_ReturnsGroupedAndUngroupedViewsAnd404ForMissingOrItemId()
    {
        Guid boxId = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid childContainerId = await Db.AddContainerAsync("Sub-box", boxId);
        Guid beans1 = await Db.AddItemAsync(
            "Beans",
            boxId,
            quantity: 2,
            minimumQuantity: 1,
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);
        Clock.Advance(TimeSpan.FromMinutes(1));
        Guid beans2 = await Db.AddItemAsync(
            "Beans",
            boxId,
            quantity: 3,
            minimumQuantity: 1,
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);
        Guid rice = await Db.AddItemAsync("Rice", boxId, quantity: 1);

        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        // Ungrouped initially.
        HttpResponseMessage ungroupedResponse = await harness.Client.GetAsync($"/api/containers/{boxId:D}/children-view");
        await AssertStatusAsync(ungroupedResponse, HttpStatusCode.OK);
        ContainerChildrenViewResponse ungrouped =
            await JsonTestOptions.ReadAsync<ContainerChildrenViewResponse>(ungroupedResponse);

        Assert.Equal(boxId, ungrouped.ContainerId);
        Assert.False(ungrouped.GlobalVirtualGroupingEnabled);
        Assert.Equal(VirtualGroupingMode.Inherit, ungrouped.ContainerVirtualGroupingMode);
        Assert.False(ungrouped.EffectiveVirtualGroupingEnabled);
        Assert.Single(ungrouped.Containers, c => c.Id == childContainerId);
        Assert.Equal(3, ungrouped.Items.Count);
        Assert.Equal(3, ungrouped.UngroupedItems.Count);
        Assert.Empty(ungrouped.VirtualGroups);

        // Enable grouping globally and verify grouped view.
        await AssertStatusAsync(
            await harness.Client.PutAsync(
                "/api/database/virtual-grouping",
                WebServerHarness.JsonBody(new { enabled = true })),
            HttpStatusCode.OK);

        HttpResponseMessage groupedResponse = await harness.Client.GetAsync($"/api/containers/{boxId:D}/children-view");
        await AssertStatusAsync(groupedResponse, HttpStatusCode.OK);
        ContainerChildrenViewResponse grouped =
            await JsonTestOptions.ReadAsync<ContainerChildrenViewResponse>(groupedResponse);

        Assert.True(grouped.GlobalVirtualGroupingEnabled);
        Assert.True(grouped.EffectiveVirtualGroupingEnabled);
        Assert.Equal(3, grouped.Items.Count);
        Assert.Equal([rice], grouped.UngroupedItems.Select(item => item.Id).ToArray());

        VirtualItemGroupResponse group = Assert.Single(grouped.VirtualGroups);
        Assert.Equal("Beans", group.Name);
        Assert.Equal(5, group.TotalQuantity);
        Assert.Equal(1, group.MinimumQuantity);
        Assert.Equal([beans1, beans2], group.Members.Select(member => member.Id).ToArray());
        Assert.Equal("Acme", Assert.Single(group.FieldValues).TextValue);

        await AssertStatusAsync(
            await harness.Client.GetAsync($"/api/containers/{Guid.NewGuid():D}/children-view"),
            HttpStatusCode.NotFound);
        await AssertStatusAsync(
            await harness.Client.GetAsync($"/api/containers/{rice:D}/children-view"),
            HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Containers_PostAndPut_PersistVirtualGroupingModeAndPreserveWhenOmitted()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage created = await PostJsonAsync(
            harness,
            "/api/containers",
            new
            {
                name = "Grouped Crate",
                containerTypeId = TestInventory.BoxContainerTypeId,
                parentContainerId = ReservedContainers.MainId,
                virtualGroupingMode = "Enabled",
            });
        await AssertStatusAsync(created, HttpStatusCode.Created);
        Guid crateId = (await JsonTestOptions.ReadAsync<CreatedResponse>(created)).Id;

        Assert.Equal(VirtualGroupingMode.Enabled, (await GetNodeAsync(harness, crateId)).VirtualGroupingMode);

        // Update with explicit Disabled mode.
        HttpResponseMessage updateDisabled = await harness.Client.PutAsync(
            $"/api/containers/{crateId:D}",
            WebServerHarness.JsonBody(new
            {
                name = "Grouped Crate",
                containerTypeId = TestInventory.BoxContainerTypeId,
                parentContainerId = ReservedContainers.MainId,
                virtualGroupingMode = "Disabled",
            }));
        await AssertStatusAsync(updateDisabled, HttpStatusCode.NoContent);
        Assert.Equal(VirtualGroupingMode.Disabled, (await GetNodeAsync(harness, crateId)).VirtualGroupingMode);

        // Update omitting virtualGroupingMode preserves Disabled.
        HttpResponseMessage updateOmitted = await harness.Client.PutAsync(
            $"/api/containers/{crateId:D}",
            WebServerHarness.JsonBody(new
            {
                name = "Grouped Crate Renamed",
                containerTypeId = TestInventory.BoxContainerTypeId,
                parentContainerId = ReservedContainers.MainId,
            }));
        await AssertStatusAsync(updateOmitted, HttpStatusCode.NoContent);
        NodeResponse afterOmitted = await GetNodeAsync(harness, crateId);
        Assert.Equal("Grouped Crate Renamed", afterOmitted.Name);
        Assert.Equal(VirtualGroupingMode.Disabled, afterOmitted.VirtualGroupingMode);
    }

    [Fact]
    public async Task GetTypes_AndUpdateDatabaseItemSort_ReadPersistAndValidateGlobalSort()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage initialTypesResponse = await harness.Client.GetAsync("/api/types");
        await AssertStatusAsync(initialTypesResponse, HttpStatusCode.OK);
        TypesResponse initialTypes = await JsonTestOptions.ReadAsync<TypesResponse>(initialTypesResponse);
        Assert.Equal(ItemSortField.Name, initialTypes.ItemSortField);
        Assert.Equal(SortDirection.Ascending, initialTypes.ItemSortDirection);

        HttpResponseMessage update = await harness.Client.PutAsync(
            "/api/database/item-sort",
            WebServerHarness.JsonBody(new { field = "ExpiryDate", direction = "Descending" }));
        await AssertStatusAsync(update, HttpStatusCode.OK);
        DatabaseItemSortResponse updated = await JsonTestOptions.ReadAsync<DatabaseItemSortResponse>(update);
        Assert.Equal(ItemSortField.ExpiryDate, updated.ItemSortField);
        Assert.Equal(SortDirection.Descending, updated.ItemSortDirection);

        GlobalItemSortSettings persisted = await Db.ItemSort.GetGlobalSortAsync();
        Assert.Equal(ItemSortField.ExpiryDate, persisted.Field);
        Assert.Equal(SortDirection.Descending, persisted.Direction);

        HttpResponseMessage refreshedTypesResponse = await harness.Client.GetAsync("/api/types");
        await AssertStatusAsync(refreshedTypesResponse, HttpStatusCode.OK);
        TypesResponse refreshedTypes = await JsonTestOptions.ReadAsync<TypesResponse>(refreshedTypesResponse);
        Assert.Equal(ItemSortField.ExpiryDate, refreshedTypes.ItemSortField);
        Assert.Equal(SortDirection.Descending, refreshedTypes.ItemSortDirection);

        // Validation errors (missing/invalid/unknown JSON members)
        await AssertStatusAsync(
            await harness.Client.PutAsync("/api/database/item-sort", WebServerHarness.JsonBody(new { direction = "Ascending" })),
            HttpStatusCode.BadRequest);
        await AssertStatusAsync(
            await harness.Client.PutAsync("/api/database/item-sort", WebServerHarness.JsonBody(new { field = "Name" })),
            HttpStatusCode.BadRequest);
        await AssertStatusAsync(
            await harness.Client.PutAsync("/api/database/item-sort", WebServerHarness.JsonBody(new { field = "Inherit", direction = "Ascending" })),
            HttpStatusCode.BadRequest);
        await AssertStatusAsync(
            await harness.Client.PutAsync("/api/database/item-sort", WebServerHarness.JsonBody(new { field = "Name", direction = "Inherit" })),
            HttpStatusCode.BadRequest);
        await AssertStatusAsync(
            await harness.Client.PutAsync("/api/database/item-sort", WebServerHarness.JsonBody(new { field = "Name", direction = "Ascending", extra = 1 })),
            HttpStatusCode.BadRequest);
        await AssertStatusAsync(
            await harness.Client.PutAsync("/api/database/item-sort", WebServerHarness.JsonBody(new { field = 1, direction = 1 })),
            HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task UpdateContainerItemSort_UpdatesOverrideAndValidatesTargetAndPayload()
    {
        Guid boxId = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage update = await harness.Client.PutAsync(
            $"/api/containers/{boxId:D}/item-sort",
            WebServerHarness.JsonBody(new { field = "MaintenanceDate", direction = "Descending" }));
        await AssertStatusAsync(update, HttpStatusCode.NoContent);

        NodeResponse node = await GetNodeAsync(harness, boxId);
        Assert.Equal(ContainerItemSortField.MaintenanceDate, node.ItemSortField);
        Assert.Equal(ContainerSortDirection.Descending, node.ItemSortDirection);

        HttpResponseMessage containersResponse = await harness.Client.GetAsync("/api/containers");
        await AssertStatusAsync(containersResponse, HttpStatusCode.OK);
        List<ContainerChoiceResponse> choices =
            await JsonTestOptions.ReadAsync<List<ContainerChoiceResponse>>(containersResponse);
        ContainerChoiceResponse choice = Assert.Single(choices, c => c.Id == boxId);
        Assert.Equal(ContainerItemSortField.MaintenanceDate, choice.ItemSortField);
        Assert.Equal(ContainerSortDirection.Descending, choice.ItemSortDirection);

        await AssertStatusAsync(
            await harness.Client.PutAsync($"/api/containers/{boxId:D}/item-sort", WebServerHarness.JsonBody(new { field = "Bogus", direction = "Ascending" })),
            HttpStatusCode.BadRequest);
        await AssertStatusAsync(
            await harness.Client.PutAsync($"/api/containers/{boxId:D}/item-sort", WebServerHarness.JsonBody(new { field = "Name", direction = "Bogus" })),
            HttpStatusCode.BadRequest);
        await AssertStatusAsync(
            await harness.Client.PutAsync($"/api/containers/{boxId:D}/item-sort", WebServerHarness.JsonBody(new { field = "Name", direction = "Ascending", extra = true })),
            HttpStatusCode.BadRequest);
        await AssertStatusAsync(
            await harness.Client.PutAsync($"/api/containers/{boxId:D}/item-sort", WebServerHarness.JsonBody(new { field = 1, direction = 1 })),
            HttpStatusCode.BadRequest);
        await AssertStatusAsync(
            await harness.Client.PutAsync($"/api/containers/{ReservedContainers.RootId:D}/item-sort", WebServerHarness.JsonBody(new { field = "Name", direction = "Ascending" })),
            HttpStatusCode.BadRequest);
        await AssertStatusAsync(
            await harness.Client.PutAsync($"/api/containers/{Guid.NewGuid():D}/item-sort", WebServerHarness.JsonBody(new { field = "Name", direction = "Ascending" })),
            HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Containers_PostAndPut_PersistItemSortAndPreserveWhenOmitted()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage created = await PostJsonAsync(
            harness,
            "/api/containers",
            new
            {
                name = "Sorted Crate",
                containerTypeId = TestInventory.BoxContainerTypeId,
                parentContainerId = ReservedContainers.MainId,
                itemSortField = "ExpiryDate",
                itemSortDirection = "Descending",
            });
        await AssertStatusAsync(created, HttpStatusCode.Created);
        Guid crateId = (await JsonTestOptions.ReadAsync<CreatedResponse>(created)).Id;

        NodeResponse afterCreate = await GetNodeAsync(harness, crateId);
        Assert.Equal(ContainerItemSortField.ExpiryDate, afterCreate.ItemSortField);
        Assert.Equal(ContainerSortDirection.Descending, afterCreate.ItemSortDirection);

        // Put omitting sort fields preserves existing values.
        HttpResponseMessage updateOmitted = await harness.Client.PutAsync(
            $"/api/containers/{crateId:D}",
            WebServerHarness.JsonBody(new
            {
                name = "Sorted Crate Renamed",
                containerTypeId = TestInventory.BoxContainerTypeId,
                parentContainerId = ReservedContainers.MainId,
            }));
        await AssertStatusAsync(updateOmitted, HttpStatusCode.NoContent);

        NodeResponse afterOmitted = await GetNodeAsync(harness, crateId);
        Assert.Equal(ContainerItemSortField.ExpiryDate, afterOmitted.ItemSortField);
        Assert.Equal(ContainerSortDirection.Descending, afterOmitted.ItemSortDirection);

        // Explicit Put updates sort fields.
        HttpResponseMessage updateExplicit = await harness.Client.PutAsync(
            $"/api/containers/{crateId:D}",
            WebServerHarness.JsonBody(new
            {
                name = "Sorted Crate Renamed",
                containerTypeId = TestInventory.BoxContainerTypeId,
                parentContainerId = ReservedContainers.MainId,
                itemSortField = "MaintenanceDate",
                itemSortDirection = "Ascending",
            }));
        await AssertStatusAsync(updateExplicit, HttpStatusCode.NoContent);

        NodeResponse afterExplicit = await GetNodeAsync(harness, crateId);
        Assert.Equal(ContainerItemSortField.MaintenanceDate, afterExplicit.ItemSortField);
        Assert.Equal(ContainerSortDirection.Ascending, afterExplicit.ItemSortDirection);
    }

    [Fact]
    public async Task ChildrenView_ReturnsSortedItemsGroupsAndEffectiveSortMetadata()
    {
        await Db.VirtualGrouping.SetGlobalEnabledAsync(true);
        Guid boxId = await Db.AddContainerAsync("Sorted Pantry", ReservedContainers.MainId);
        await Db.AddItemAsync("Water", boxId, quantity: 1, expiryDate: new DateOnly(2029, 5, 1));
        await Db.AddItemAsync("Water", boxId, quantity: 1, expiryDate: new DateOnly(2029, 5, 1));
        await Db.AddItemAsync("Beans", boxId, quantity: 1, expiryDate: new DateOnly(2027, 2, 1));
        await Db.AddItemAsync("Torch", boxId, typeId: TestInventory.LightingTypeId, quantity: 1, expiryDate: null);

        await Db.ItemSort.SetGlobalSortAsync(ItemSortField.ExpiryDate, SortDirection.Descending);
        await Db.ItemSort.SetContainerSortAsync(boxId, ContainerItemSortField.Inherit, ContainerSortDirection.Ascending);

        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        HttpResponseMessage ascResponse = await harness.Client.GetAsync($"/api/containers/{boxId:D}/children-view");
        await AssertStatusAsync(ascResponse, HttpStatusCode.OK);
        ContainerChildrenViewResponse ascView =
            await JsonTestOptions.ReadAsync<ContainerChildrenViewResponse>(ascResponse);

        Assert.Equal(ItemSortField.ExpiryDate, ascView.GlobalItemSortField);
        Assert.Equal(SortDirection.Descending, ascView.GlobalItemSortDirection);
        Assert.Equal(ContainerItemSortField.Inherit, ascView.ContainerItemSortField);
        Assert.Equal(ContainerSortDirection.Ascending, ascView.ContainerItemSortDirection);
        Assert.Equal(ItemSortField.ExpiryDate, ascView.EffectiveItemSortField);
        Assert.Equal(SortDirection.Ascending, ascView.EffectiveItemSortDirection);

        // Undated "Torch" stays last in Ascending and Descending.
        Assert.Equal(["Beans", "Water", "Water", "Torch"], ascView.Items.Select(i => i.Name).ToArray());
        Assert.Equal(["Beans", "Torch"], ascView.UngroupedItems.Select(i => i.Name).ToArray());
        Assert.Equal("Water", Assert.Single(ascView.VirtualGroups).Name);

        await Db.ItemSort.SetContainerSortAsync(boxId, ContainerItemSortField.Inherit, ContainerSortDirection.Inherit);

        HttpResponseMessage descResponse = await harness.Client.GetAsync($"/api/containers/{boxId:D}/children-view");
        await AssertStatusAsync(descResponse, HttpStatusCode.OK);
        ContainerChildrenViewResponse descView =
            await JsonTestOptions.ReadAsync<ContainerChildrenViewResponse>(descResponse);

        Assert.Equal(SortDirection.Descending, descView.EffectiveItemSortDirection);
        Assert.Equal(["Water", "Water", "Beans", "Torch"], descView.Items.Select(i => i.Name).ToArray());
        Assert.Equal(["Beans", "Torch"], descView.UngroupedItems.Select(i => i.Name).ToArray());
    }

    [Fact]
    public async Task MoveVirtualGroup_MovesMembersLogsMovementsAndValidatesErrors()
    {
        await Db.VirtualGrouping.SetGlobalEnabledAsync(true);
        Guid sourceBox = await Db.AddContainerAsync("Source", ReservedContainers.MainId);
        Guid targetBox = await Db.AddContainerAsync("Target", ReservedContainers.MainId);
        Guid disabledBox = await Db.AddContainerAsync("Disabled", ReservedContainers.MainId);
        await Db.VirtualGrouping.SetContainerModeAsync(disabledBox, VirtualGroupingMode.Disabled);

        Guid item1 = await Db.AddItemAsync("Beans", sourceBox, quantity: 2);
        Clock.Advance(TimeSpan.FromMinutes(1));
        Guid item2 = await Db.AddItemAsync("Beans", sourceBox, quantity: 3);
        await Db.AddItemAsync("Beans", disabledBox, quantity: 1);
        await Db.AddItemAsync("Beans", disabledBox, quantity: 1);

        VirtualItemGroup group = Assert.Single((await Db.Tree.GetContainerChildrenViewAsync(sourceBox)).VirtualGroups);
        string fakeKey = new string('b', 64);

        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        // Validation errors: empty containerId, invalid groupKey, unknown source, missing group, disabled container, Root target, unknown JSON member.
        await AssertStatusAsync(
            await PostJsonAsync(harness, $"/api/containers/{sourceBox:D}/virtual-groups/move", new { groupKey = group.GroupKey, containerId = Guid.Empty }),
            HttpStatusCode.BadRequest);
        await AssertStatusAsync(
            await PostJsonAsync(harness, $"/api/containers/{sourceBox:D}/virtual-groups/move", new { groupKey = "bad", containerId = targetBox }),
            HttpStatusCode.BadRequest);
        await AssertStatusAsync(
            await PostJsonAsync(harness, $"/api/containers/{sourceBox:D}/virtual-groups/move", new { groupKey = group.GroupKey, containerId = targetBox, extra = true }),
            HttpStatusCode.BadRequest);
        await AssertStatusAsync(
            await PostJsonAsync(harness, $"/api/containers/{Guid.NewGuid():D}/virtual-groups/move", new { groupKey = group.GroupKey, containerId = targetBox }),
            HttpStatusCode.NotFound);
        await AssertStatusAsync(
            await PostJsonAsync(harness, $"/api/containers/{sourceBox:D}/virtual-groups/move", new { groupKey = fakeKey, containerId = targetBox }),
            HttpStatusCode.NotFound);
        await AssertStatusAsync(
            await PostJsonAsync(harness, $"/api/containers/{disabledBox:D}/virtual-groups/move", new { groupKey = group.GroupKey, containerId = targetBox }),
            HttpStatusCode.BadRequest);
        await AssertStatusAsync(
            await PostJsonAsync(harness, $"/api/containers/{sourceBox:D}/virtual-groups/move", new { groupKey = group.GroupKey, containerId = ReservedContainers.RootId }),
            HttpStatusCode.BadRequest);

        HttpResponseMessage rootSource = await PostJsonAsync(
            harness,
            $"/api/containers/{ReservedContainers.RootId:D}/virtual-groups/move",
            new { groupKey = group.GroupKey, containerId = targetBox });
        await AssertStatusAsync(rootSource, HttpStatusCode.BadRequest);
        ProblemResponse rootProblem = await JsonTestOptions.ReadAsync<ProblemResponse>(rootSource);
        Assert.Equal("Root cannot hold items.", rootProblem.Detail);

        // Same-container move succeeds with 0 moved items.
        HttpResponseMessage sameContainer = await PostJsonAsync(
            harness,
            $"/api/containers/{sourceBox:D}/virtual-groups/move",
            new { groupKey = group.GroupKey, containerId = sourceBox });
        await AssertStatusAsync(sameContainer, HttpStatusCode.OK);
        MoveVirtualGroupResponse samePayload = await JsonTestOptions.ReadAsync<MoveVirtualGroupResponse>(sameContainer);
        Assert.Equal(0, samePayload.MovedItems);
        Assert.Equal(item1, samePayload.FirstMovedItemId);
        Assert.Equal(group.GroupKey, samePayload.DestinationGroupKey);

        // Valid move to targetBox.
        HttpResponseMessage moved = await PostJsonAsync(
            harness,
            $"/api/containers/{sourceBox:D}/virtual-groups/move",
            new { groupKey = group.GroupKey, containerId = targetBox });
        await AssertStatusAsync(moved, HttpStatusCode.OK);
        MoveVirtualGroupResponse movedPayload = await JsonTestOptions.ReadAsync<MoveVirtualGroupResponse>(moved);
        Assert.Equal(2, movedPayload.MovedItems);
        Assert.Equal(item1, movedPayload.FirstMovedItemId);
        Assert.NotNull(movedPayload.DestinationGroupKey);
        Assert.NotEqual(group.GroupKey, movedPayload.DestinationGroupKey);

        ContainerChildrenView targetView = await Db.Tree.GetContainerChildrenViewAsync(targetBox);
        VirtualItemGroup targetGroup = Assert.Single(targetView.VirtualGroups);
        Assert.Equal(movedPayload.DestinationGroupKey, targetGroup.GroupKey);
        Assert.Equal([item1, item2], targetGroup.Members.Select(m => m.Id).ToArray());

        // Move into a container where virtual grouping is disabled returns DestinationGroupKey == null.
        HttpResponseMessage movedToDisabled = await PostJsonAsync(
            harness,
            $"/api/containers/{targetBox:D}/virtual-groups/move",
            new { groupKey = targetGroup.GroupKey, containerId = disabledBox });
        await AssertStatusAsync(movedToDisabled, HttpStatusCode.OK);
        MoveVirtualGroupResponse disabledPayload =
            await JsonTestOptions.ReadAsync<MoveVirtualGroupResponse>(movedToDisabled);
        Assert.Equal(2, disabledPayload.MovedItems);
        Assert.Equal(item1, disabledPayload.FirstMovedItemId);
        Assert.Null(disabledPayload.DestinationGroupKey);

        MovementLogPage logPage = await Db.MovementLog.GetEntriesAsync(new MovementLogQuery(Limit: 10));
        Assert.Equal(4, logPage.Entries.Count);
        Assert.True((await Db.MovementLog.VerifyAsync()).IsIntact);
    }

    [Fact]
    public async Task ContainerEndpoints_ReturnRecursiveSubtreeItemTotalsExcludingContentItems()
    {
        await using WebServerHarness harness = await StartAsync();
        await SignInAsync(harness);

        Guid garage = await Db.AddContainerAsync("Garage", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", garage);
        await Db.AddItemAsync("Beans", garage, TestInventory.CannedFoodTypeId, quantity: 2.5);
        await Db.AddItemAsync(
            "Torch",
            shelf,
            TestInventory.LightingTypeId,
            quantity: 3.5,
            fieldValues: [TestInventory.Text(TestInventory.LightingModelFieldId, "T1")]);
        await Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Garage note",
            BuiltInTypes.NoteItemTypeId,
            shelf,
            Quantity: 1,
            ExpiryDate: null,
            MaintenanceDate: null,
            FieldValues: [],
            NoteText: "Stored"));

        NodeResponse garageNode = await GetNodeAsync(harness, garage);
        Assert.Equal(2, garageNode.ChildCount);
        Assert.Equal(2, garageNode.TotalItemCount);
        Assert.Equal(6.0, garageNode.TotalItemQuantity, 6);

        HttpResponseMessage childrenResponse =
            await harness.Client.GetAsync($"/api/containers/{ReservedContainers.MainId:D}/children");
        await AssertStatusAsync(childrenResponse, HttpStatusCode.OK);
        List<NodeSummaryResponse> mainChildren =
            await JsonTestOptions.ReadAsync<List<NodeSummaryResponse>>(childrenResponse);
        NodeSummaryResponse garageChild = Assert.Single(mainChildren, node => node.Id == garage);
        Assert.Equal(2, garageChild.TotalItemCount);
        Assert.Equal(6.0, garageChild.TotalItemQuantity, 6);

        HttpResponseMessage viewResponse =
            await harness.Client.GetAsync($"/api/containers/{ReservedContainers.MainId:D}/children-view");
        await AssertStatusAsync(viewResponse, HttpStatusCode.OK);
        ContainerChildrenViewResponse mainView =
            await JsonTestOptions.ReadAsync<ContainerChildrenViewResponse>(viewResponse);
        Assert.Equal(2, mainView.TotalItemCount);
        Assert.Equal(6.0, mainView.TotalItemQuantity, 6);
        NodeSummaryResponse viewGarage = Assert.Single(mainView.Containers, node => node.Id == garage);
        Assert.Equal(2, viewGarage.TotalItemCount);
        Assert.Equal(6.0, viewGarage.TotalItemQuantity, 6);
    }

    private Task<WebServerHarness> StartAsync() => WebServerHarness.StartAsync(Db, Clock);

    private static async Task SignInAsync(WebServerHarness harness, HttpClient? client = null)
    {
        HttpResponseMessage response = client is null
            ? await harness.LoginAsync()
            : await client.PostAsync(
                "/api/auth/login",
                WebServerHarness.JsonBody(new { userName = harness.UserName, password = harness.Password }));

        await AssertStatusAsync(response, HttpStatusCode.NoContent);
    }

    private static Task<HttpResponseMessage> PostJsonAsync(
        WebServerHarness harness,
        string path,
        object body) =>
        harness.Client.PostAsync(path, WebServerHarness.JsonBody(body));

    private static Task<HttpResponseMessage> PostChunkedAsync(
        WebServerHarness harness,
        string path,
        string body,
        string mediaType)
    {
        HttpRequestMessage request = new(HttpMethod.Post, path)
        {
            Content = new ChunkedStringContent(body, mediaType),
        };
        request.Headers.TransferEncodingChunked = true;
        return harness.Client.SendAsync(request);
    }

    private sealed class ChunkedStringContent : HttpContent
    {
        private readonly byte[] _bytes;

        public ChunkedStringContent(string content, string mediaType)
        {
            _bytes = Encoding.UTF8.GetBytes(content);
            Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(mediaType);
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(_bytes, 0, _bytes.Length);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private static Task<HttpResponseMessage> UpdateItemAsync(
        WebServerHarness harness,
        Guid itemId,
        Guid containerId,
        Guid itemTypeId,
        string? noteText = null,
        IReadOnlyList<object>? listEntries = null) =>
        harness.Client.PutAsync(
            $"/api/items/{itemId:D}",
            WebServerHarness.JsonBody(new
            {
                name = "Item",
                itemTypeId,
                containerId,
                quantity = 1.0,
                noteText,
                listEntries,
            }));

    private static async Task<Guid> CreateItemAsync(WebServerHarness harness, object body)
    {
        HttpResponseMessage response = await PostJsonAsync(harness, "/api/items", body);
        await AssertStatusAsync(response, HttpStatusCode.Created);
        return (await JsonTestOptions.ReadAsync<CreatedResponse>(response)).Id;
    }

    private static async Task<NodeResponse> GetNodeAsync(WebServerHarness harness, Guid id)
    {
        HttpResponseMessage response = await harness.Client.GetAsync($"/api/nodes/{id:D}");
        await AssertStatusAsync(response, HttpStatusCode.OK);
        return await JsonTestOptions.ReadAsync<NodeResponse>(response);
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

    private static Task AssertProblemContentTypeAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return Task.CompletedTask;
    }

    private static void DeleteDatabaseFiles(string databasePath)
    {
        foreach (string path in new[] { databasePath, databasePath + "-wal", databasePath + "-shm" })
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
                // The test's temporary directory is removed at teardown.
            }
        }
    }

    private sealed record CreatedResponse(Guid Id);

    private sealed record MeResponse(Guid Id, string UserName);

    private sealed record ProblemResponse(int? Status, string? Title, string? Detail);

    private sealed record ContainerChoiceResponse(
        Guid Id,
        string Name,
        Guid? ParentContainerId,
        string TypeName,
        bool IsSystem,
        string Path,
        int Depth,
        bool CanEdit,
        bool CanMove,
        bool CanDelete,
        bool CanDuplicate,
        VirtualGroupingMode VirtualGroupingMode,
        ContainerItemSortField ItemSortField = ContainerItemSortField.Inherit,
        ContainerSortDirection ItemSortDirection = ContainerSortDirection.Inherit,
        int TotalItemCount = 0,
        double TotalItemQuantity = 0);

    private sealed record PathNodeResponse(Guid Id, string Name, Guid TypeId, string TypeName, bool IsSystem);

    private sealed record NodeSummaryResponse(
        Guid Id,
        string Kind,
        string Name,
        Guid TypeId,
        string TypeName,
        int ChildCount,
        bool IsSystem,
        bool CanEdit,
        bool CanMove,
        bool CanDelete,
        bool CanDuplicate,
        double? Quantity,
        DateOnly? ExpiryDate,
        DateOnly? MaintenanceDate,
        Guid? ParentContainerId,
        string? TypeIconKey,
        string? ItemKind,
        VirtualGroupingMode VirtualGroupingMode,
        ContainerItemSortField ItemSortField = ContainerItemSortField.Inherit,
        ContainerSortDirection ItemSortDirection = ContainerSortDirection.Inherit,
        int TotalItemCount = 0,
        double TotalItemQuantity = 0);

    private sealed record VirtualItemGroupResponse(
        string GroupKey,
        Guid ContainerId,
        string Name,
        Guid ItemTypeId,
        string TypeName,
        string? TypeIconKey,
        string ItemKind,
        double TotalQuantity,
        double MinimumQuantity,
        DateOnly? ExpiryDate,
        DateOnly? MaintenanceDate,
        List<FieldValueResponse> FieldValues,
        List<NodeSummaryResponse> Members);

    private sealed record ContainerChildrenViewResponse(
        Guid ContainerId,
        bool GlobalVirtualGroupingEnabled,
        VirtualGroupingMode ContainerVirtualGroupingMode,
        bool EffectiveVirtualGroupingEnabled,
        List<NodeSummaryResponse> Containers,
        List<NodeSummaryResponse> Items,
        List<NodeSummaryResponse> UngroupedItems,
        List<VirtualItemGroupResponse> VirtualGroups,
        ItemSortField GlobalItemSortField = ItemSortField.Name,
        SortDirection GlobalItemSortDirection = SortDirection.Ascending,
        ContainerItemSortField ContainerItemSortField = ContainerItemSortField.Inherit,
        ContainerSortDirection ContainerItemSortDirection = ContainerSortDirection.Inherit,
        ItemSortField EffectiveItemSortField = ItemSortField.Name,
        SortDirection EffectiveItemSortDirection = SortDirection.Ascending,
        int TotalItemCount = 0,
        double TotalItemQuantity = 0);

    private sealed record NodeResponse(
        Guid Id,
        string Kind,
        string Name,
        Guid TypeId,
        string TypeName,
        int ChildCount,
        bool IsSystem,
        bool CanEdit,
        bool CanMove,
        bool CanDelete,
        bool CanDuplicate,
        double? Quantity,
        DateOnly? ExpiryDate,
        DateOnly? MaintenanceDate,
        Guid? ParentContainerId,
        string? TypeIconKey,
        string? ItemKind,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt,
        List<FieldValueResponse> FieldValues,
        string? NoteText,
        List<ListEntryResponse>? ListEntries,
        AttachmentResponse? Attachment,
        VirtualGroupingMode VirtualGroupingMode,
        ContainerItemSortField ItemSortField = ContainerItemSortField.Inherit,
        ContainerSortDirection ItemSortDirection = ContainerSortDirection.Inherit,
        int TotalItemCount = 0,
        double TotalItemQuantity = 0);

    private sealed record FieldValueResponse(
        Guid FieldDefinitionId,
        string Name,
        string FieldType,
        bool IsRequired,
        double? NumberValue,
        string? TextValue);

    private sealed record ListEntryResponse(Guid? Id, string? Text, bool IsChecked);

    private sealed record AttachmentResponse(
        string FileName,
        string? ContentType,
        long Length,
        string Sha256,
        DateTimeOffset CreatedAt);

    private sealed record DeleteContainerResponse(
        int DeletedContainers,
        int DeletedItems,
        int ReparentedContainers,
        int ReparentedItems);

    private sealed record TypesResponse(
        List<ItemTypeResponse> ItemTypes,
        List<ContainerTypeResponse> ContainerTypes,
        List<ProfileResponse> Profiles,
        string DefaultProfileKey,
        bool VirtualGroupingEnabled,
        ItemSortField ItemSortField = ItemSortField.Name,
        SortDirection ItemSortDirection = SortDirection.Ascending);

    private sealed record DatabaseItemSortResponse(
        ItemSortField ItemSortField,
        SortDirection ItemSortDirection);

    private sealed record MoveVirtualGroupResponse(
        int MovedItems,
        Guid? FirstMovedItemId,
        string? DestinationGroupKey);

    private sealed record ProfileResponse(
        string Key,
        string Name,
        string Description,
        int DisplayOrder,
        bool IsBuiltIn);

    private sealed record DatabaseProfileResponse(string DefaultProfileKey);

    private sealed record DatabaseVirtualGroupingResponse(bool VirtualGroupingEnabled);

    private sealed record ItemTypeResponse(
        Guid Id,
        string Name,
        string Kind,
        bool IsBuiltIn,
        string? IconKey,
        List<FieldDefinitionResponse> Fields,
        List<string> ProfileKeys);

    private sealed record ContainerTypeResponse(
        Guid Id,
        string Name,
        bool IsBuiltIn,
        string? IconKey,
        List<FieldDefinitionResponse> Fields,
        List<string> ProfileKeys);

    private sealed record FieldDefinitionResponse(
        Guid Id,
        string Name,
        string FieldType,
        bool IsRequired,
        int DisplayOrder,
        string? HelpText);
}
