using Avalonia.Input;

namespace Woodpile.App;

internal static class ShortcutChord
{
    public static string From(KeyEventArgs e) => From(e.Key, e.KeyModifiers);

    public static string From(Key key, KeyModifiers modifiers)
    {
        var hasPlatform = modifiers.HasFlag(Shortcuts.PlatformModifier);
        if (!hasPlatform && (modifiers.HasFlag(KeyModifiers.Control) || modifiers.HasFlag(KeyModifiers.Meta)))
        {
            return string.Empty;
        }

        var parts = new List<string>(4);
        if (hasPlatform)
        {
            parts.Add("Ctrl");
        }

        if (modifiers.HasFlag(KeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        if (modifiers.HasFlag(KeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        parts.Add(key.ToString());
        return ShortcutCatalog.Normalize(string.Join('+', parts));
    }
}
