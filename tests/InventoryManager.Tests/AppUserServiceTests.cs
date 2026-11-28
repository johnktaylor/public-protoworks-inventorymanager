using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Core.Security;
using InventoryManager.Data;
using InventoryManager.Data.Services;
using InventoryManager.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Web users stored in the active inventory database: names are trimmed and
/// unique ignoring case, passwords are only ever stored as a hash, and the last
/// user cannot be deleted.
/// </summary>
public sealed class AppUserServiceTests : DatabaseTest
{
    private const string Password = "correct horse battery";

    private AppUserService Users => Db.AppUsers;

    [Fact]
    public async Task CreateAsync_TrimsTheName_AndStoresAHashRatherThanThePassword()
    {
        AppUserSummary created = await Users.CreateAsync("  Alice  ", Password);

        Assert.Equal("Alice", created.UserName);
        Assert.Equal("Alice", (await Users.GetAsync(created.Id))!.UserName);

        await using var context = await Db.CreateContextAsync();
        AppUser stored = await context.AppUsers.SingleAsync(user => user.Id == created.Id);

        Assert.NotEqual(Password, stored.PasswordHash);
        Assert.StartsWith("$pbkdf2-sha256$", stored.PasswordHash);
        Assert.True(PasswordHasher.Verify(Password, stored.PasswordHash));
    }

    [Fact]
    public async Task CreateAsync_WithADuplicateNameIgnoringCase_IsRejected()
    {
        await Users.CreateAsync("Alice", Password);

        InventoryRuleException exception =
            await Assert.ThrowsAsync<InventoryRuleException>(
                () => Users.CreateAsync("alice", Password));

        Assert.Contains("already exists", exception.Message);
    }

    [Fact]
    public async Task CreateAsync_WithANonAsciiCaseDuplicate_IsRejected()
    {
        // SQLite's NOCASE folds ASCII only; the service must still treat these as
        // the same name on every platform.
        await Users.CreateAsync("Änne", Password);

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Users.CreateAsync("änne", Password));
    }

    [Fact]
    public async Task CreateAsync_WithAnInvalidPassword_IsRejected()
    {
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Users.CreateAsync("Alice", "too short"));
    }

    [Fact]
    public async Task CreateAsync_WithANameContainingAControlCharacter_IsRejected()
    {
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Users.CreateAsync("Ali\u0007ce", Password));
    }

    [Fact]
    public async Task CreateAsync_WithAWhitespaceOnlyName_IsRejected()
    {
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Users.CreateAsync("   ", Password));
    }

    [Fact]
    public async Task CreateAsync_WithANameOverTheMaximumLength_IsRejected()
    {
        string name = new('a', NameRules.MaxUserNameLength + 1);

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Users.CreateAsync(name, Password));
    }

    [Fact]
    public async Task CreateAsync_AtTheMaximumNameLength_IsAllowed()
    {
        string name = new('a', NameRules.MaxUserNameLength);

        AppUserSummary created = await Users.CreateAsync(name, Password);

        Assert.Equal(name, created.UserName);
    }

    [Fact]
    public async Task ListAsync_IsOrderedByName_AndReturnsTheStoredSummaries()
    {
        AppUserSummary zoe = await Users.CreateAsync("zoe", Password);
        AppUserSummary alice = await Users.CreateAsync("Alice", Password);

        IReadOnlyList<AppUserSummary> users = await Users.ListAsync();

        Assert.Equal(["Alice", "zoe"], users.Select(user => user.UserName));
        Assert.Equal(alice.Id, users[0].Id);
        Assert.Equal(zoe.Id, users[1].Id);
        Assert.All(users, user => Assert.NotEqual(default, user.CreatedAt));
    }

    [Fact]
    public async Task GetAsync_WithAnUnknownId_ReturnsNull()
    {
        Assert.Null(await Users.GetAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task RenameAsync_ChangesTheNameAndBumpsUpdatedAt()
    {
        AppUserSummary created = await Users.CreateAsync("Alice", Password);
        Clock.Advance(TimeSpan.FromMinutes(5));

        AppUserSummary renamed = await Users.RenameAsync(created.Id, "  Alicia  ");

        Assert.Equal("Alicia", renamed.UserName);
        Assert.Equal(created.CreatedAt, renamed.CreatedAt);
        Assert.True(renamed.UpdatedAt > created.UpdatedAt);
    }

    [Fact]
    public async Task RenameAsync_ToAnotherUsersNameIgnoringCase_IsRejected()
    {
        AppUserSummary alice = await Users.CreateAsync("Alice", Password);
        await Users.CreateAsync("Bob", Password);

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Users.RenameAsync(alice.Id, "bob"));
    }

    [Fact]
    public async Task RenameAsync_ToItsOwnNameInDifferentCase_IsAllowed()
    {
        AppUserSummary created = await Users.CreateAsync("Alice", Password);

        AppUserSummary renamed = await Users.RenameAsync(created.Id, "alice");

        Assert.Equal("alice", renamed.UserName);
    }

    [Fact]
    public async Task ChangePasswordAsync_WithTheWrongCurrentPassword_Throws_AndKeepsTheOldPassword()
    {
        AppUserSummary user = await Users.CreateAsync("Alice", Password);

        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => Users.ChangePasswordAsync(user.Id, "wrong password value", "another good password"));

        Assert.NotNull(await Users.AuthenticateAsync("Alice", Password));
        Assert.Null(await Users.AuthenticateAsync("Alice", "another good password"));
    }

    [Fact]
    public async Task ChangePasswordAsync_ReplacesThePassword_AndInvalidatesTheOldOne()
    {
        AppUserSummary user = await Users.CreateAsync("Alice", Password);

        await Users.ChangePasswordAsync(user.Id, Password, "another good password");

        Assert.Null(await Users.AuthenticateAsync("Alice", Password));
        Assert.NotNull(await Users.AuthenticateAsync("Alice", "another good password"));
    }

    [Fact]
    public async Task ChangePasswordAsync_WithAnInvalidNewPassword_Throws_AndKeepsTheOldPassword()
    {
        AppUserSummary user = await Users.CreateAsync("Alice", Password);

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Users.ChangePasswordAsync(user.Id, Password, "short"));

        Assert.NotNull(await Users.AuthenticateAsync("Alice", Password));
    }

    [Fact]
    public async Task ResetPasswordAsync_ReplacesThePasswordWithoutTheCurrentOne()
    {
        AppUserSummary user = await Users.CreateAsync("Alice", Password);

        await Users.ResetPasswordAsync(user.Id, "another good password");

        Assert.Null(await Users.AuthenticateAsync("Alice", Password));
        Assert.NotNull(await Users.AuthenticateAsync("Alice", "another good password"));
    }

    [Fact]
    public async Task ResetPasswordAsync_WithAnInvalidNewPassword_Throws_AndKeepsTheOldPassword()
    {
        AppUserSummary user = await Users.CreateAsync("Alice", Password);

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Users.ResetPasswordAsync(user.Id, "short"));

        Assert.NotNull(await Users.AuthenticateAsync("Alice", Password));
    }

    [Fact]
    public async Task DeleteAsync_RemovesTheUser()
    {
        AppUserSummary user = await Users.CreateAsync("Alice", Password);
        await Users.CreateAsync("Bob", Password);

        await Users.DeleteAsync(user.Id);

        Assert.Equal(["Bob"], (await Users.ListAsync()).Select(row => row.UserName));
        Assert.Null(await Users.GetAsync(user.Id));
    }

    [Fact]
    public async Task DeleteAsync_WithOnlyOneUser_IsRejected()
    {
        AppUserSummary user = await Users.CreateAsync("Alice", Password);

        InventoryRuleException exception =
            await Assert.ThrowsAsync<InventoryRuleException>(() => Users.DeleteAsync(user.Id));

        Assert.Contains("last user", exception.Message);
        Assert.Single(await Users.ListAsync());
    }

    [Fact]
    public async Task DeleteAsync_WithAnUnknownId_Throws()
    {
        await Users.CreateAsync("Alice", Password);

        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Users.DeleteAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task AuthenticateAsync_MatchesTheNameIgnoringCase_AndTrimsTheInput()
    {
        AppUserSummary created = await Users.CreateAsync("Alice", Password);

        AppUserSummary? authenticated = await Users.AuthenticateAsync("  alice  ", Password);

        Assert.NotNull(authenticated);
        Assert.Equal(created.Id, authenticated.Id);
        Assert.Equal("Alice", authenticated.UserName);
    }

    [Fact]
    public async Task AuthenticateAsync_WithAWrongPassword_ReturnsNull()
    {
        await Users.CreateAsync("Alice", Password);

        Assert.Null(await Users.AuthenticateAsync("Alice", "wrong password value"));
    }

    [Fact]
    public async Task AuthenticateAsync_WithAnUnknownName_ReturnsNull()
    {
        await Users.CreateAsync("Alice", Password);

        Assert.Null(await Users.AuthenticateAsync("Nobody", Password));
    }

    [Fact]
    public async Task CreateAsync_NormalisesToNfc_AndRejectsTheDecomposedSpelling()
    {
        string composed = "\u00C5ngstrom";
        string decomposed = "A\u030Angstrom";

        AppUserSummary created = await Users.CreateAsync(decomposed, Password);

        Assert.Equal(composed, created.UserName);
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Users.CreateAsync(composed.ToLowerInvariant(), Password));
    }

    [Fact]
    public async Task AuthenticateAsync_MatchesEquivalentUnicodeSpellings()
    {
        await Users.CreateAsync("A\u030Angstrom", Password);

        Assert.NotNull(await Users.AuthenticateAsync("\u00C5ngstrom", Password));
        Assert.NotNull(await Users.AuthenticateAsync("\u00E5ngstrom", Password));
    }

    [Fact]
    public async Task AuthenticateAsync_RehashesAnOldHashAfterASuccessfulLogin()
    {
        string oldHash = CreateEncodedHash(Password, iterations: 210_000);
        DateTimeOffset createdAt = Clock.GetUtcNow();
        AppUser legacy = new()
        {
            Id = Guid.NewGuid(),
            UserName = "Legacy",
            PasswordHash = oldHash,
            CreatedAt = createdAt,
            UpdatedAt = createdAt,
        };

        await using (InventoryDbContext context = await Db.CreateContextAsync())
        {
            context.AppUsers.Add(legacy);
            await context.SaveChangesAsync();
        }

        Clock.Advance(TimeSpan.FromMinutes(1));
        AppUserSummary? authenticated = await Users.AuthenticateAsync("Legacy", Password);

        Assert.NotNull(authenticated);
        await using (InventoryDbContext context = await Db.CreateContextAsync())
        {
            AppUser stored = await context.AppUsers.SingleAsync(user => user.Id == legacy.Id);

            Assert.StartsWith("$pbkdf2-sha256$600000$", stored.PasswordHash, StringComparison.Ordinal);
            Assert.NotEqual(oldHash, stored.PasswordHash);
            Assert.True(PasswordHasher.Verify(Password, stored.PasswordHash));
            Assert.True(stored.UpdatedAt > createdAt);
        }
    }

    [Fact]
    public async Task AuthenticateAsync_DoesNotRehashOverAPasswordResetThatCommitsDuringVerification()
    {
        const string oldPassword = Password;
        const string newPassword = "a completely new password";
        string oldHash = CreateEncodedHash(oldPassword, iterations: 210_000);
        DateTimeOffset now = Clock.GetUtcNow();
        AppUser legacy = new()
        {
            Id = Guid.NewGuid(),
            UserName = "Legacy",
            PasswordHash = oldHash,
            CreatedAt = now,
            UpdatedAt = now,
        };

        await using (InventoryDbContext context = await Db.CreateContextAsync())
        {
            context.AppUsers.Add(legacy);
            await context.SaveChangesAsync();
        }

        ControllablePasswordHasher hasher = new();
        AppUserService controlled = new(Db.Contexts, Clock, hasher);
        Task<AppUserSummary?> authentication = controlled.AuthenticateAsync("Legacy", oldPassword);
        await hasher.VerifyStarted.WaitAsync(TimeSpan.FromSeconds(10));

        await Db.AppUsers.ResetPasswordAsync(legacy.Id, newPassword);
        string resetHash;
        await using (InventoryDbContext context = await Db.CreateContextAsync())
        {
            resetHash = (await context.AppUsers.SingleAsync(user => user.Id == legacy.Id)).PasswordHash;
        }

        hasher.ReleaseVerify();
        Assert.NotNull(await authentication);

        await using (InventoryDbContext context = await Db.CreateContextAsync())
        {
            AppUser stored = await context.AppUsers.SingleAsync(user => user.Id == legacy.Id);
            Assert.Equal(resetHash, stored.PasswordHash);
            Assert.False(PasswordHasher.Verify(oldPassword, stored.PasswordHash));
            Assert.True(PasswordHasher.Verify(newPassword, stored.PasswordHash));
        }

        Assert.Null(await Db.AppUsers.AuthenticateAsync("Legacy", oldPassword));
        Assert.NotNull(await Db.AppUsers.AuthenticateAsync("Legacy", newPassword));
    }

    [Fact]
    public async Task WriteFailuresThatAreNotDuplicateNames_AreNotReportedAsDuplicates()
    {
        await Db.ExecuteSqlAsync("""
            CREATE TRIGGER TR_AppUsers_RejectAll
            BEFORE INSERT ON AppUsers
            BEGIN
                SELECT RAISE(ABORT, 'forced insert failure');
            END;
            """);

        await Assert.ThrowsAsync<DbUpdateException>(
            () => Users.CreateAsync("Alice", Password));
    }

    [Fact]
    public async Task TwoConcurrentDeletesOfTheLastTwoUsers_LeaveExactlyOneUser()
    {
        AppUserSummary alice = await Users.CreateAsync("Alice", Password);
        AppUserSummary bob = await Users.CreateAsync("Bob", Password);

        Exception?[] results = await Task.WhenAll(
            CaptureAsync(() => Users.DeleteAsync(alice.Id)),
            CaptureAsync(() => Users.DeleteAsync(bob.Id)));

        Assert.Single(results, result => result is null);
        Exception failure = Assert.Single(results, result => result is not null)!;
        Assert.IsType<InventoryRuleException>(failure);
        Assert.Single(await Users.ListAsync());
    }

    private static async Task<Exception?> CaptureAsync(Func<Task> action)
    {
        try
        {
            await action();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private static string CreateEncodedHash(string password, int iterations)
    {
        byte[] salt = Enumerable.Range(1, 16).Select(value => (byte)value).ToArray();
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            32);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"$pbkdf2-sha256${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}");
    }
}
