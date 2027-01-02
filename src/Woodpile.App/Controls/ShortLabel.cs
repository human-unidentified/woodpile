using Avalonia.Controls;

namespace Woodpile.App.Controls;

/// <summary>A label with a short form, which <see cref="ShortLabelRow"/> shows when the full one does not fit.</summary>
public sealed class ShortLabel : TextBlock
{
    public ShortLabel() => TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;

    public string FullText { get; set; } = string.Empty;

    public string ShortText { get; set; } = string.Empty;

    protected override Type StyleKeyOverride => typeof(TextBlock);
}
