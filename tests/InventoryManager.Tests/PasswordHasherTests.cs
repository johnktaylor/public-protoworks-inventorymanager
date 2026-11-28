using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using InventoryManager.Core.Security;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The PBKDF2 password hash format used by web users. These tests assert
/// behaviour only: a correct password verifies, a wrong or damaged stored value
/// does not, and an unknown user still spends the dummy verification.
/// </summary>
public sealed class PasswordHasherTests
{
    [Fact]
    public void Hash_WritesADistinctPhcValue_ThatVerifies()
    {
        string first = PasswordHasher.Hash("correct horse battery");
        string second = PasswordHasher.Hash("correct horse battery");

        Assert.Equal(600_000, PasswordHasher.Iterations);
        Assert.StartsWith("$pbkdf2-sha256$600000$", first);
        Assert.NotEqual(first, second);
        Assert.True(PasswordHasher.Verify("correct horse battery", first));
        Assert.True(PasswordHasher.Verify("correct horse battery", second));
    }

    [Fact]
    public void Verify_WithTheWrongPassword_ReturnsFalse()
    {
        string hash = PasswordHasher.Hash("correct horse battery");

        Assert.False(PasswordHasher.Verify("Correct horse battery", hash));
        Assert.False(PasswordHasher.Verify("correct horse batter", hash));
        Assert.False(PasswordHasher.Verify(string.Empty, hash));
    }

    [Fact]
    public void Verify_WithANullPassword_ReturnsFalse()
    {
        string hash = PasswordHasher.Hash("correct horse battery");

        Assert.False(PasswordHasher.Verify(null, hash));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("plain-text")]
    [InlineData("$pbkdf2-sha512$210000$c2FsdA==$aGFzaA==")]
    [InlineData("$pbkdf2-sha256$not-a-number$c2FsdA==$aGFzaA==")]
    [InlineData("$pbkdf2-sha256$0$c2FsdA==$aGFzaA==")]
    [InlineData("$pbkdf2-sha256$1000001$c2FsdA==$aGFzaA==")]
    [InlineData("$pbkdf2-sha256$210000$***$aGFzaA==")]
    [InlineData("$pbkdf2-sha256$210000$c2FsdA==$***")]
    [InlineData("$pbkdf2-sha256$210000$$")]
    [InlineData("$pbkdf2-sha256$210000$c2FsdA==")]
    public void Verify_WithAMalformedStoredValue_ReturnsFalseInsteadOfThrowing(string? encoded)
    {
        Assert.False(PasswordHasher.Verify("correct horse battery", encoded));
    }

    [Theory]
    [InlineData("anything")]
    [InlineData("")]
    public void VerifyDummy_AlwaysReturnsFalse(string password)
    {
        Assert.False(PasswordHasher.VerifyDummy(password));
    }

    [Fact]
    public void VerifyDummy_WithANullPassword_ReturnsFalse()
    {
        Assert.False(PasswordHasher.VerifyDummy(null));
    }

    [Fact]
    public void Hash_RejectsANullPassword()
    {
        Assert.Throws<ArgumentNullException>(() => PasswordHasher.Hash(null!));
    }

    [Fact]
    public void Verify_AnOld210000IterationHashStillVerifies()
    {
        string encoded = CreateEncodedHash("correct horse battery", iterations: 210_000);

        Assert.True(PasswordHasher.Verify("correct horse battery", encoded));
        Assert.False(PasswordHasher.Verify("wrong password value", encoded));
    }

    [Theory]
    [InlineData("$pbkdf2-sha256$210000$c2FsdA==$aGFzaA==", true)]
    [InlineData("$pbkdf2-sha256$599999$c2FsdA==$aGFzaA==", true)]
    [InlineData("$pbkdf2-sha256$600000$c2FsdA==$aGFzaA==", false)]
    [InlineData("$pbkdf2-sha256$700000$c2FsdA==$aGFzaA==", false)]
    [InlineData("", true)]
    [InlineData("plain-text", true)]
    [InlineData("$pbkdf2-sha256$not-a-number$c2FsdA==$aGFzaA==", true)]
    public void NeedsRehash_ReportsOnlyWeakerOrDamagedStoredHashes(string encoded, bool expected)
    {
        Assert.Equal(expected, PasswordHasher.NeedsRehash(encoded));
    }

    [Fact]
    public async Task HashAsync_DoesNotRunTheKeyDerivationOnTheCallingThread()
    {
        Task<string> hash = PasswordHasher.HashAsync("correct horse battery");

        Assert.False(hash.IsCompleted);
        Assert.True(PasswordHasher.Verify("correct horse battery", await hash));
    }

    [Fact]
    public async Task VerifyAsync_DoesNotRunTheKeyDerivationOnTheCallingThread()
    {
        string encoded = PasswordHasher.Hash("correct horse battery");

        Task<bool> verify = PasswordHasher.VerifyAsync("correct horse battery", encoded);

        Assert.False(verify.IsCompleted);
        Assert.True(await verify);
    }

    [Fact]
    public async Task VerifyDummyAsync_AlwaysReturnsFalse()
    {
        Assert.False(await PasswordHasher.VerifyDummyAsync("anything"));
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
