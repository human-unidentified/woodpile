namespace Woodpile.App.Views;

public sealed record DialogSizing(
    double Width,
    double? Height,
    double MinWidth,
    double? MinHeight,
    DialogResize Resize)
{
    public static DialogSizing Fixed(double width) => new(width, null, width, null, DialogResize.Fixed);

    public static DialogSizing WidthOnly(double width) => new(width, null, width, null, DialogResize.Width);

    public static implicit operator DialogSizing(DialogSize size) => size switch
    {
        DialogSize.Large => new DialogSizing((double)size, null, 640, 440, DialogResize.Both),
        _ => Fixed((double)size),
    };
}
