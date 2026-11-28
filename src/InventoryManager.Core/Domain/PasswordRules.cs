namespace InventoryManager.Core.Domain;

/// <summary>
/// The password policy shared by the desktop user manager and the web API. A
/// password is never trimmed: whitespace is part of the secret, but a password
/// made only of whitespace is rejected because it is almost certainly a mistake.
/// </summary>
public static class PasswordRules
{
    public const int MinLength = 12;

    public const int MaxLength = 256;

    /// <summary>
    /// Returns the password unchanged when it satisfies the policy; otherwise
    /// throws an <see cref="InventoryRuleException"/> with a message that is safe
    /// to show to the user.
    /// </summary>
    public static string Validate(string? password)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            throw new InventoryRuleException("A password is required.");
        }

        if (password.Length < MinLength)
        {
            throw new InventoryRuleException(
                $"A password must be at least {MinLength} characters long.");
        }

        if (password.Length > MaxLength)
        {
            throw new InventoryRuleException(
                $"A password must be {MaxLength} characters or fewer.");
        }

        return password;
    }
}
