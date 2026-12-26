using System.Globalization;
using Avalonia.Controls;
using Woodpile.App.Converters;

namespace Woodpile.Tests.App;

public sealed class PixelGridLengthTests
{
    [Theory]
    [InlineData(120)]
    [InlineData(0)]
    [InlineData(0.5)]
    public void Width_ConvertsToPixelLength(double value)
    {
        var result = PixelGridLength.Width.Convert(value, typeof(GridLength), null, CultureInfo.InvariantCulture);

        var length = Assert.IsType<GridLength>(result);
        Assert.Equal(GridUnitType.Pixel, length.GridUnitType);
        Assert.Equal(value, length.Value);
    }

    [Fact]
    public void Width_RejectsNegativeLength()
    {
        Assert.Throws<ArgumentException>(() =>
            PixelGridLength.Width.Convert(-1d, typeof(GridLength), null, CultureInfo.InvariantCulture));
    }
}
