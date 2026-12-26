using Avalonia.Controls;
using Avalonia.Data.Converters;

namespace Woodpile.App.Converters;

public static class PixelGridLength
{
    public static readonly FuncValueConverter<double, GridLength> Width =
        new(value => new GridLength(value));
}
