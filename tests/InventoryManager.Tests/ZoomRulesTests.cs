using InventoryManager.Core.Models;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The single source of truth for pane zoom: 50%–200% in 10% steps. The UI
/// snaps and clamps, while a persisted value is validated strictly so a
/// hand-edited settings file cannot silently change the user's intent.
/// </summary>
public sealed class ZoomRulesTests
{
    [Theory]
    [InlineData(0.94, 0.9)]
    [InlineData(1.04, 1.0)]
    [InlineData(1.06, 1.1)]
    [InlineData(1.24, 1.2)]
    [InlineData(1.25, 1.3)]
    [InlineData(1.96, 2.0)]
    public void Normalize_SnapsToTheNearestTenPercentStep(double value, double expected)
    {
        Assert.Equal(expected, ZoomRules.Normalize(value), precision: 10);
    }

    [Theory]
    [InlineData(0.0, 0.5)]
    [InlineData(0.44, 0.5)]
    [InlineData(0.49, 0.5)]
    [InlineData(2.01, 2.0)]
    [InlineData(2.6, 2.0)]
    [InlineData(100.0, 2.0)]
    [InlineData(-5.0, 0.5)]
    public void Normalize_ClampsToTheSupportedRange(double value, double expected)
    {
        Assert.Equal(expected, ZoomRules.Normalize(value), precision: 10);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Normalize_NonFinite_FallsBackTo100Percent(double value)
    {
        Assert.Equal(ZoomRules.Default, ZoomRules.Normalize(value));
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(0.7)]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void NormalizePersisted_KeepsAValidTenPercentStep(double value)
    {
        Assert.Equal(value, ZoomRules.NormalizePersisted(value), precision: 10);
    }

    [Theory]
    [InlineData(0.49)]
    [InlineData(0.55)]
    [InlineData(1.05)]
    [InlineData(1.15)]
    [InlineData(1.99)]
    [InlineData(2.01)]
    [InlineData(2.5)]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    public void NormalizePersisted_RejectsOffStepOrOutOfRangeValuesTo100Percent(double value)
    {
        Assert.Equal(ZoomRules.Default, ZoomRules.NormalizePersisted(value));
    }

    [Fact]
    public void NormalizePersisted_MissingValue_Returns100Percent()
    {
        Assert.Equal(ZoomRules.Default, ZoomRules.NormalizePersisted(null));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void NormalizePersisted_NonFinite_Returns100Percent(double value)
    {
        Assert.Equal(ZoomRules.Default, ZoomRules.NormalizePersisted(value));
    }
}
