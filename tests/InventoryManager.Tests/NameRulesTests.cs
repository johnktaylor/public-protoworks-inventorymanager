using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// User-supplied names are trimmed and length-bounded, and a name from an
/// untrusted file must not carry terminal escape sequences into logs or dialogs.
/// </summary>
public sealed class NameRulesTests
{
    [Theory]
    [InlineData("bad\u0007name")]
    [InlineData("bad\u200Bname")]
    public void NormalizeNodeName_RejectsControlAndFormatCharacters(string name)
    {
        Assert.Throws<InventoryRuleException>(() => NameRules.NormalizeNodeName(name));
    }

    [Theory]
    [InlineData("bad\u0007type")]
    [InlineData("bad\u200Btype")]
    public void NormalizeTypeName_RejectsControlAndFormatCharacters(string name)
    {
        Assert.Throws<InventoryRuleException>(() => NameRules.NormalizeTypeName(name));
    }

    [Theory]
    [InlineData("bad\u0007field")]
    [InlineData("bad\u200Bfield")]
    public void NormalizeFieldName_RejectsControlAndFormatCharacters(string name)
    {
        Assert.Throws<InventoryRuleException>(() => NameRules.NormalizeFieldName(name));
    }

    [Fact]
    public void NormalizeNodeName_TrimsOrdinaryWhitespace()
    {
        Assert.Equal("Shelf", NameRules.NormalizeNodeName("  Shelf  "));
    }

    [Fact]
    public void TruncateNodeName_DoesNotSplitASurrogatePair()
    {
        string value = new string('a', NameRules.MaxNodeNameLength - 1) + "\U0001F600";

        string truncated = NameRules.TruncateNodeName(value);

        Assert.Equal(NameRules.MaxNodeNameLength - 1, truncated.Length);
        Assert.DoesNotContain('\uFFFD', truncated);
    }

    [Theory]
    [InlineData("bad\u0007name", "bad\uFFFDname")]
    [InlineData("bad\u200Bname", "bad\uFFFDname")]
    [InlineData("bad\u202Ename", "bad\uFFFDname")]
    public void ToDisplaySafeText_ReplacesControlAndFormatCharacters(
        string name,
        string expected)
    {
        Assert.Equal(expected, NameRules.ToDisplaySafeText(name));
    }

    [Fact]
    public void ToDisplaySafeText_LeavesOrdinaryTextAndWhitespaceAlone()
    {
        Assert.Equal("  Shelf  ", NameRules.ToDisplaySafeText("  Shelf  "));
        Assert.Equal(string.Empty, NameRules.ToDisplaySafeText(null));
        Assert.Equal(string.Empty, NameRules.ToDisplaySafeText(string.Empty));
    }
}
