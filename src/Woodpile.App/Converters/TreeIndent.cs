using Avalonia;
using Avalonia.Data.Converters;
using Woodpile.App.Themes;

namespace Woodpile.App.Converters;

public static class TreeIndent
{
    public static readonly FuncValueConverter<int, Thickness> Margin =
        new(depth => new Thickness(UiTokens.Space(12) * depth, 0, 0, 0));
}
