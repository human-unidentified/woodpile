using Avalonia.Data.Converters;
using Avalonia.Media;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public static class DiffFontConverters
{
    public static readonly IValueConverter Typeface =
        new FuncValueConverter<FontSelection?, Typeface?>(font => font?.ToTypeface());

    public static readonly IValueConverter Family =
        new FuncValueConverter<FontSelection?, FontFamily>(font => font?.ToTypeface().FontFamily ?? FontFamily.Default);
}
