using InventoryManager.Core.Domain;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The shared password policy: 12 to 256 characters, whitespace is part of the
/// secret, and a password made only of whitespace is rejected.
/// </summary>
public sealed class PasswordRulesTests
{
    [Fact]
    public void Validate_AtTheMinimumLength_ReturnsThePasswordUnchanged()
    {
        string password = new('a', PasswordRules.MinLength);

        Assert.Same(password, PasswordRules.Validate(password));
    }

    [Fact]
    public void Validate_AtTheMaximumLength_ReturnsThePasswordUnchanged()
    {
        string password = new('a', PasswordRules.MaxLength);

        Assert.Same(password, PasswordRules.Validate(password));
    }

    [Fact]
    public void Validate_BelowTheMinimumLength_Throws()
    {
        string password = new('a', PasswordRules.MinLength - 1);

        InventoryRuleException exception =
            Assert.Throws<InventoryRuleException>(() => PasswordRules.Validate(password));

        Assert.Contains("at least 12", exception.Message);
    }

    [Fact]
    public void Validate_AboveTheMaximumLength_Throws()
    {
        string password = new('a', PasswordRules.MaxLength + 1);

        InventoryRuleException exception =
            Assert.Throws<InventoryRuleException>(() => PasswordRules.Validate(password));

        Assert.Contains("256", exception.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t\n")]
    [InlineData("            ")]
    public void Validate_WithOnlyWhitespace_Throws(string? password)
    {
        Assert.Throws<InventoryRuleException>(() => PasswordRules.Validate(password));
    }

    [Fact]
    public void Validate_DoesNotTrimWhitespace()
    {
        string password = "  a password  ";

        string validated = PasswordRules.Validate(password);

        Assert.Equal(password, validated);
        Assert.StartsWith("  ", validated);
        Assert.EndsWith("  ", validated);
    }

    [Fact]
    public void Validate_CountsSurroundingWhitespaceTowardTheMinimumLength()
    {
        // Eleven characters plus two spaces is thirteen, so it satisfies the
        // policy even though only eleven characters are visible.
        string password = " abcdefghijk ";

        Assert.Equal(password, PasswordRules.Validate(password));
    }
}
