using Avalonia.Controls;
using Avalonia.Media;

namespace Woodpile.App.Themes;

/// <summary>Turns the highlight of the row under the pointer on or off. Buttons, menus, tabs and dialogs keep theirs.</summary>
internal static class RowHighlight
{
    private static readonly string[] Keys = ["WpRowHoverBrush", "WpFileHistoryHoverBrush"];

    public static void Apply(IResourceDictionary resources, bool isOn)
    {
        foreach (var key in Keys)
        {
            // A resource of the app wins over the theme tokens. Without it, the token of the current theme is back.
            if (isOn)
            {
                resources.Remove(key);
            }
            else
            {
                resources[key] = Brushes.Transparent;
            }
        }
    }
}
