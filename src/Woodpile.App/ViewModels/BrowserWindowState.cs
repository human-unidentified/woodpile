namespace Woodpile.App.ViewModels;

/// <summary>Size, place and tree width of a Browse files window. A <c>null</c> value means "not saved yet".</summary>
public sealed record BrowserWindowState(int? X, int? Y, double? Width, double? Height, bool Maximized, double TreeWidth)
{
    public static BrowserWindowState Default { get; } = new(null, null, null, null, false, 0);
}
