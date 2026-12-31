namespace Woodpile.App.Views;

public sealed record DialogSizing(
    double Width,
    double? Height,
    double MinWidth,
    double? MinHeight,
    DialogResize Resize)
{
    /// <summary>Only a window with <see cref="DialogResize.Both"/> keeps its size for the next time.</summary>
    public bool RemembersSize { get; init; } = true;

    public static DialogSizing Fixed(double width) => new(width, null, width, null, DialogResize.Fixed);

    public static DialogSizing WidthOnly(double width) => new(width, null, width, null, DialogResize.Width);

    public static implicit operator DialogSizing(DialogSize size) => size switch
    {
        DialogSize.Large => new DialogSizing((double)size, null, 640, 440, DialogResize.Both),
        _ => Fixed((double)size),
    };
}
