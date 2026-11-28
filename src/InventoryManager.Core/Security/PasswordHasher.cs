using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace InventoryManager.Core.Security;

/// <summary>
/// PBKDF2-HMAC-SHA256 password hashing in a PHC-style string. The parameters
/// are part of the stored value, so a hash written by an older build still
/// verifies when the defaults change.
/// </summary>
/// <remarks>
/// The format is <c>$pbkdf2-sha256$&lt;iterations&gt;$&lt;salt&gt;$&lt;hash&gt;</c>
/// with base64 salt and hash. Comparison uses
/// <see cref="CryptographicOperations.FixedTimeEquals"/>. The key derivation is
/// deliberately slow, so the async entry points run it on the thread pool and
/// callers stay asynchronous end to end.
/// </remarks>
public static class PasswordHasher
{
    /// <summary>
    /// Iteration count for newly written hashes. This is OWASP's current figure
    /// for PBKDF2-HMAC-SHA256 (the 210,000 figure applies to SHA-512).
    /// </summary>
    public const int Iterations = 600_000;

    private const int SaltLength = 16;
    private const int HashLength = 32;
    private const int MaximumAcceptedIterations = 1_000_000;
    private const string Algorithm = "pbkdf2-sha256";
    private const string Prefix = "$" + Algorithm + "$";

    /// <summary>
    /// A hash of a value nobody knows, used to spend the same time on an unknown
    /// user name as on a real one. Created once per process, lazily, because the
    /// key derivation is deliberately expensive.
    /// </summary>
    private static readonly Lazy<string> _dummyHash =
        new(() => Hash("inventory-manager-dummy-password"), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Hashes a password with a fresh random salt.</summary>
    public static string Hash(string password)
    {
        ArgumentNullException.ThrowIfNull(password);

        byte[] salt = RandomNumberGenerator.GetBytes(SaltLength);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            HashLength);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{Prefix}{Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}");
    }

    /// <summary>Hashes off the calling thread so a UI/session thread is not frozen.</summary>
    public static Task<string> HashAsync(string password, CancellationToken cancellationToken = default) =>
        Task.Run(() => Hash(password), cancellationToken);

    /// <summary>
    /// Verifies a password against a stored hash. A malformed stored value is a
    /// failed verification, not an exception: a damaged row must not turn a login
    /// attempt into a server error.
    /// </summary>
    public static bool Verify(string? password, string? encoded)
    {
        if (password is null || string.IsNullOrEmpty(encoded) ||
            !encoded.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        string[] parts = encoded.Split('$');

        // "", algorithm, iterations, salt, hash
        if (parts.Length != 5 ||
            !string.Equals(parts[1], Algorithm, StringComparison.Ordinal) ||
            !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int iterations) ||
            iterations is < 1 or > MaximumAcceptedIterations)
        {
            return false;
        }

        byte[] salt;
        byte[] expected;

        try
        {
            salt = Convert.FromBase64String(parts[3]);
            expected = Convert.FromBase64String(parts[4]);
        }
        catch (FormatException)
        {
            return false;
        }

        if (salt.Length == 0 || expected.Length == 0)
        {
            return false;
        }

        byte[] actual = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            expected.Length);

        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>Verifies off the calling thread so a UI/session thread is not frozen.</summary>
    public static Task<bool> VerifyAsync(
        string? password,
        string? encoded,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Verify(password, encoded), cancellationToken);

    /// <summary>
    /// Spends the same work as a real verification against a fixed dummy hash, so
    /// an unknown user name cannot be distinguished by response time.
    /// </summary>
    public static bool VerifyDummy(string? password) => Verify(password, _dummyHash.Value);

    /// <summary>Dummy verification off the calling thread.</summary>
    public static Task<bool> VerifyDummyAsync(
        string? password,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => VerifyDummy(password), cancellationToken);

    /// <summary>
    /// True when a stored hash uses weaker parameters than the current defaults.
    /// A hash written by a newer build with more iterations is left alone.
    /// </summary>
    public static bool NeedsRehash(string? encoded)
    {
        if (string.IsNullOrEmpty(encoded) || !encoded.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return true;
        }

        string[] parts = encoded.Split('$');

        return parts.Length != 5 ||
               !string.Equals(parts[1], Algorithm, StringComparison.Ordinal) ||
               !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int iterations) ||
               iterations < Iterations;
    }
}
