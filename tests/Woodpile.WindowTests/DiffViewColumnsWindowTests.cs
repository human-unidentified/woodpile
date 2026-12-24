using System.Globalization;
using Avalonia.Controls;
using Avalonia.Media;
using Woodpile.App.Controls;
using Woodpile.Git.Model;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DiffViewColumnsWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task NumberColumn_FitsALineNumberOfSixDigits() => await app.RunAsync(driver =>
    {
        var view = new DiffViewControl { DiffTypeface = new Typeface("Cascadia Mono, Consolas") };
        new Window { Width = 600, Height = 300, Content = view }.Show(driver.Window);

        view.Lines = [new DiffLine(DiffLineKind.Context, 1, 1, "short")];
        var narrow = view.NumberColumnWidth;
        view.Lines = [new DiffLine(DiffLineKind.Context, 525460, 525460, "long")];

        var number = new FormattedText(
            "525460",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            view.DiffTypeface!.Value,
            view.DiffFontSize,
            Brushes.Black);
        Assert.True(view.NumberColumnWidth >= number.Width + 6, $"{view.NumberColumnWidth} for {number.Width}");
        Assert.True(view.NumberColumnWidth > narrow);
        return Task.CompletedTask;
    });
}
