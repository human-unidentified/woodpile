using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Woodpile.App;

internal static class ShortcutFocusRule
{
    public static bool ShouldSkip(Key key, KeyModifiers modifiers, bool focusIsTextInput) =>
        focusIsTextInput
        && modifiers == KeyModifiers.None
        && key is Key.Escape or Key.Enter;

    public static bool SkipWindowKey(KeyEventArgs e, Control? focused, bool clearSelection = false)
    {
        var textInput = FindTextBox(focused);
        if (!ShouldSkip(e.Key, e.KeyModifiers, textInput is not null))
        {
            return false;
        }

        if (clearSelection && e.Key == Key.Escape && textInput is { } box && box.SelectionStart != box.SelectionEnd)
        {
            box.ClearSelection();
            e.Handled = true;
        }

        return true;
    }

    private static TextBox? FindTextBox(Control? control)
    {
        for (var visual = (Visual?)control; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is TextBox box)
            {
                return box;
            }
        }

        return null;
    }
}
