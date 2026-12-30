using Avalonia.Input;

namespace Woodpile.App;

internal static class ShortcutChord
{
    public static string From(KeyEventArgs e)
    {
        var parts = new List<string>(4);
        if (e.KeyModifiers.HasFlag(Shortcuts.PlatformModifier))
        {
            parts.Add("Ctrl");
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        parts.Add(e.Key.ToString());
        return ShortcutCatalog.Normalize(string.Join('+', parts));
    }
}
