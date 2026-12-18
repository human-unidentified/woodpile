using Avalonia.Input;

namespace Woodpile.App;

internal static class Shortcuts
{
    public static bool IsMacOS => OperatingSystem.IsMacOS();

    public static string Modifier => IsMacOS ? "Cmd" : "Ctrl";

    public static KeyModifiers PlatformModifier => IsMacOS ? KeyModifiers.Meta : KeyModifiers.Control;

    public static string Format(string text) =>
        text.Replace("Ctrl", Modifier, StringComparison.Ordinal);
}
