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
    [InlineData("GET", "/api/containers")]
    [InlineData("GET", "/api/nodes/5d0b1a8e-0f6a-4f1e-9c3b-000000000002")]
    [InlineData("GET", "/api/containers/5d0b1a8e-0f6a-4f1e-9c3b-000000000002/children")]
    [InlineData("GET", "/api/containers/5d0b1a8e-0f6a-4f1e-9c3b-000000000002/path")]
    [InlineData("POST", "/api/containers")]
    [InlineData("PUT", "/api/containers/5d0b1a8e-0f6a-4f1e-9c3b-000000000002")]
    [InlineData("DELETE", "/api/containers/5d0b1a8e-0f6a-4f1e-9c3b-000000000002?mode=cascade")]
    [InlineData("POST", "/api/items")]
    [InlineData("PUT", "/api/items/5d0b1a8e-0f6a-4f1e-9c3b-000000000002")]
    [InlineData("DELETE", "/api/items/5d0b1a8e-0f6a-4f1e-9c3b-000000000002")]
    [InlineData("POST", "/api/containers/5d0b1a8e-0f6a-4f1e-9c3b-000000000002/move")]
    [InlineData("POST", "/api/items/5d0b1a8e-0f6a-4f1e-9c3b-000000000002/move")]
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
        Assert.Contains(
            "default-src 'self'",
            response.Headers.GetValues("Content-Security-Policy").Single(),
            StringComparison.Ordinal);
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
        Assert.Equal(16, types.Profiles.Count);

        HttpResponseMessage switchResponse = await harness.Client.PutAsync(
            "/api/database/profile",
            WebServerHarness.JsonBody(new { profileKey = "electronics-workshop" }));
        await AssertStatusAsync(switchResponse, HttpStatusCode.OK);
        DatabaseProfileResponse updated = await JsonTestOptions.ReadAsync<DatabaseProfileResponse>(switchResponse);
        Assert.Equal("electronics-workshop", updated.DefaultProfileKey);
        Assert.Equal("electronics-workshop", await Db.Profiles.GetDefaultProfileKeyAsync());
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
        bool CanDelete);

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
        double? Quantity,
        DateOnly? ExpiryDate,
        DateOnly? MaintenanceDate,
        Guid? ParentContainerId,
        string? TypeIconKey,
        string? ItemKind);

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
        AttachmentResponse? Attachment);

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
        string DefaultProfileKey);

    private sealed record ProfileResponse(
        string Key,
        string Name,
        string Description,
        int DisplayOrder,
        bool IsBuiltIn);

    private sealed record DatabaseProfileResponse(string DefaultProfileKey);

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
