using System.Globalization;
using Avalonia.Media;
using InventoryManager.Converters;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The value mapping behind each pane's <c>LayoutTransformControl</c>. A valid
/// zoom becomes a uniform scale; anything unusable becomes a safe 100% scale
/// rather than an identity-by-accident or a broken layout.
/// </summary>
public sealed class ZoomToTransformConverterTests
{
    [Theory]
    [InlineData(0.5)]
    [InlineData(0.7)]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void Convert_AValidZoom_ReturnsAUniformScaleTransform(double zoom)
    {
        ScaleTransform transform = Assert.IsType<ScaleTransform>(Convert(zoom));

        Assert.Equal(zoom, transform.ScaleX, precision: 10);
        Assert.Equal(zoom, transform.ScaleY, precision: 10);
    }

    [Theory]
    [InlineData(0.25, 0.5)]
    [InlineData(0.44, 0.5)]
    [InlineData(1.06, 1.1)]
    [InlineData(1.24, 1.2)]
    [InlineData(2.5, 2.0)]
    public void Convert_AnOutOfRangeOrOffStepZoom_BecomesAValidScale(
        double input,
        double expected)
    {
        ScaleTransform transform = Assert.IsType<ScaleTransform>(Convert(input));

        Assert.Equal(expected, transform.ScaleX, precision: 10);
        Assert.Equal(expected, transform.ScaleY, precision: 10);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    public void Convert_AnUnusableZoom_FallsBackTo100Percent(double zoom)
    {
        ScaleTransform transform = Assert.IsType<ScaleTransform>(Convert(zoom));

        Assert.Equal(1.0, transform.ScaleX);
        Assert.Equal(1.0, transform.ScaleY);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("1.5")]
    [InlineData(true)]
    public void Convert_ANonNumericValue_FallsBackTo100Percent(object? value)
    {
        ScaleTransform transform = Assert.IsType<ScaleTransform>(Convert(value));

        Assert.Equal(1.0, transform.ScaleX);
        Assert.Equal(1.0, transform.ScaleY);
    }

    [Fact]
    public void Convert_EachCall_ReturnsANewUniformTransform()
    {
        object? first = Convert(1.5);
        object? second = Convert(1.5);

        Assert.NotSame(first, second);
        Assert.IsType<ScaleTransform>(first);
        Assert.IsType<ScaleTransform>(second);
    }

    private static object? Convert(object? value) =>
        new ZoomToTransformConverter().Convert(
            value,
            typeof(ITransform),
            parameter: null,
            CultureInfo.InvariantCulture);
}
