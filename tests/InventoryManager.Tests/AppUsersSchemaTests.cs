using System.Text.Json;
using InventoryManager.Core.Models;
using InventoryManager.Data;
using InventoryManager.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The AppUsers table and the boundaries around it: SQLite enforces the
/// case-insensitive unique name and the non-empty check constraints, and user
/// credentials never travel through JSONL or an external database import.
/// </summary>
public sealed class AppUsersSchemaTests : DatabaseTest
{
    [Fact]
    public async Task InitialCreateMigration_IsAppliedToANewDatabase()
    {
        IReadOnlyList<string> migrations = await Db.Workspace.GetAppliedMigrationsAsync();

        Assert.Equal(
            [
                "20261122134332_InitialCreate",
                "20261214002040_AddVirtualGrouping",
                "20261215212536_AddItemSorting",
            ],
            migrations);
    }

    [Fact]
    public async Task AppUsersTable_HasTheCaseInsensitiveUniqueNameIndexAndCheckConstraints()
    {
        await using var context = await Db.CreateContextAsync();

        string tableSql = await ScalarAsync(
            context,
            "SELECT sql AS \"Value\" FROM sqlite_master WHERE type = 'table' AND name = 'AppUsers'");
        string indexSql = await ScalarAsync(
            context,
            "SELECT sql AS \"Value\" FROM sqlite_master WHERE type = 'index' AND name = 'IX_AppUsers_UserName'");

        Assert.Contains("COLLATE NOCASE", tableSql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CK_AppUsers_UserNameLength", tableSql, StringComparison.Ordinal);
        Assert.Contains("CK_AppUsers_PasswordHashLength", tableSql, StringComparison.Ordinal);
        Assert.Contains("UNIQUE", indexSql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("UserName", indexSql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AppUsersTable_RejectsAWhitespaceOnlyName()
    {
        await Assert.ThrowsAsync<SqliteException>(
            () => Db.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO AppUsers (Id, UserName, PasswordHash, CreatedAt, UpdatedAt)
                VALUES ({Guid.NewGuid()}, {"   "}, {"a-hash"}, {"2026-01-01T00:00:00+00:00"}, {"2026-01-01T00:00:00+00:00"})
                """));
    }

    [Fact]
    public async Task AppUsersTable_RejectsAnEmptyPasswordHash()
    {
        await Assert.ThrowsAsync<SqliteException>(
            () => Db.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO AppUsers (Id, UserName, PasswordHash, CreatedAt, UpdatedAt)
                VALUES ({Guid.NewGuid()}, {"Alice"}, {""}, {"2026-01-01T00:00:00+00:00"}, {"2026-01-01T00:00:00+00:00"})
                """));
    }

    [Fact]
    public async Task AppUsersTable_RejectsADuplicateNameThatDiffersOnlyInAsciiCase()
    {
        await Db.AppUsers.CreateAsync("Alice", "correct horse battery");

        await Assert.ThrowsAsync<SqliteException>(
            () => Db.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO AppUsers (Id, UserName, PasswordHash, CreatedAt, UpdatedAt)
                VALUES ({Guid.NewGuid()}, {"alice"}, {"a-hash"}, {"2026-01-01T00:00:00+00:00"}, {"2026-01-01T00:00:00+00:00"})
                """));
    }

    [Fact]
    public async Task ExportJsonLines_ContainsNoUserRecordsOrCredentials()
    {
        await Db.AppUsers.CreateAsync("webuser-secret", "correct horse battery");
        string path = Path.Combine(Db.Directory, "export-with-users.jsonl");

        await Db.Exporter.ExportJsonLinesAsync(path);

        string[] lines = await File.ReadAllLinesAsync(path);
        Assert.NotEmpty(lines);
        Assert.DoesNotContain(lines, line => line.Contains("webuser-secret", StringComparison.Ordinal));

        foreach (string line in lines)
        {
            using JsonDocument document = JsonDocument.Parse(line);

            if (!document.RootElement.TryGetProperty("recordType", out JsonElement recordType))
            {
                continue;
            }

            Assert.DoesNotContain(
                "appUser",
                recordType.GetString() ?? string.Empty,
                StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task JsonLinesRoundTrip_DoesNotCarryUsersIntoTheTarget()
    {
        await Db.AppUsers.CreateAsync("webuser-secret", "correct horse battery");
        string path = Path.Combine(Db.Directory, "roundtrip-with-users.jsonl");
        await Db.Exporter.ExportJsonLinesAsync(path);

        await using TestDatabase target = await TestDatabase.CreateAsync(Clock);
        await target.Importer.ImportJsonLinesAsync(path);

        Assert.Empty(await target.AppUsers.ListAsync());
    }

    [Fact]
    public async Task ExternalDatabaseImport_LeavesTargetUsersAndTheSourceUsersAlone()
    {
        await Db.AppUsers.CreateAsync("target-user", "correct horse battery");

        await using TestDatabase source = await TestDatabase.CreateAsync(Clock);
        await source.AppUsers.CreateAsync("source-user", "correct horse battery");

        await Db.Importer.ImportDatabaseAsync(source.DatabasePath);

        Assert.Equal(
            ["target-user"],
            (await Db.AppUsers.ListAsync()).Select(user => user.UserName));
        Assert.Equal(
            ["source-user"],
            (await source.AppUsers.ListAsync()).Select(user => user.UserName));
    }

    private static async Task<string> ScalarAsync(
        InventoryDbContext context,
        string sql)
    {
        string? value = await context.Database
            .SqlQueryRaw<string>(sql)
            .SingleOrDefaultAsync();

        return value ?? string.Empty;
    }
}
