using Avalonia.Controls;
using Avalonia.Data.Converters;

namespace Woodpile.App.Converters;

public static class LastChangeColumnWidth
{
    public static readonly FuncValueConverter<bool, GridLength> Width =
        new(visible => visible ? GridLength.Star : new GridLength(0));
}
