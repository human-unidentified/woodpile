using System.Globalization;
using Avalonia.Data.Converters;

namespace Woodpile.App.Converters;

public sealed class HalfWidthConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double width ? Math.Max(0, width * 0.5) : double.PositiveInfinity;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
