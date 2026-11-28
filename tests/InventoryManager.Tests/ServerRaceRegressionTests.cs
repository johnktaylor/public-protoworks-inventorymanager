using System.Net;
using System.Text.Json;
using InventoryManager.Core.Domain;
using InventoryManager.Data;
using InventoryManager.Server;
using InventoryManager.Tests.Support;
using Microsoft.Data.Sqlite;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The database-switch race: a running server is bound to the database path it
/// captured at start, so an in-flight request must never follow the desktop to
/// the next database.
/// </summary>
[Collection("Server tests")]
public sealed class ServerRaceRegressionTests : DatabaseTest
{
    [Fact]
    public async Task AnInFlightWrite_AcrossADatabaseSwitch_ReachesOnlyTheOriginalDatabase()
    {
        await using WebServerHarness harness = await WebServerHarness.StartAsync(Db, Clock);
        await SignInAsync(harness);
        await using TestDatabase second = await TestDatabase.CreateAsync(Clock);

        string name = "race-" + Guid.NewGuid().ToString("N");
        GatedRequestContent content = new(JsonSerializer.Serialize(
            new
            {
                name,
                containerTypeId = TestInventory.BoxContainerTypeId,
                parentContainerId = ReservedContainers.MainId,
            },
            JsonTestOptions.Default));

        using HttpRequestMessage request = new(HttpMethod.Post, "/api/containers")
        {
            Content = content,
        };
        Task<HttpResponseMessage> pending = harness.Client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead);
        await content.Started.WaitAsync(TimeSpan.FromSeconds(10));

        // The workspace follows the desktop to the next database while the
        // request is still active. The server's own factory is fixed to the
        // database it started with, so the write must not follow it.
        await Db.Workspace.OpenAsync(second.DatabasePath);
        content.Release();

        HttpResponseMessage response = await pending;
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        Assert.True(await ContainerExistsAsync(Db.DatabasePath, name));
        Assert.False(await ContainerExistsAsync(second.DatabasePath, name));
    }

    private static async Task SignInAsync(WebServerHarness harness)
    {
        HttpResponseMessage response = await harness.LoginAsync();
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<bool> ContainerExistsAsync(string databasePath, string name)
    {
        await using SqliteConnection connection = new(
            new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadOnly,
                ForeignKeys = true,
            }.ToString());
        await connection.OpenAsync();

        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Containers WHERE Name = $name;";
        command.Parameters.AddWithValue("$name", name);

        return Convert.ToInt64(await command.ExecuteScalarAsync()) > 0;
    }
}
