using Avalonia.Controls;

namespace Woodpile.App.Views;

/// <summary>Says that a diff is too large to show, and offers to read it all.</summary>
public sealed partial class LargeDiffNotice : Border
{
    public LargeDiffNotice() => InitializeComponent();
}
