using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.Platform.Storage;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

/// <summary>The compact line height option: menu, saved choice, row heights and scroll place.</summary>
[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DiffCompactLineHeightWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task RowHeights_FollowTheCompactFormula_ForSmallNormalAndLargeFonts() => await app.RunAsync(driver =>
    {
        var view = CreateView();
        var window = Show(driver, view);
        view.Lines = [new DiffLine(DiffLineKind.Context, 1, 1, "Ag")];
        foreach (var size in new[] { 8.0, 13.0, 32.0 })
        {
            view.DiffFontSize = size;
            view.CompactLineHeight = false;
            var normal = Math.Max(10.0, Math.Ceiling(size * 1.55));
            Assert.Equal(normal, view.RowHeight);
            Assert.Equal(normal, view.HunkHeaderRowHeight);

            view.CompactLineHeight = true;
            var compact = Math.Max(view.TextHeight, Math.Ceiling(size * 1.3));
            Assert.Equal(compact, view.RowHeight);
            Assert.True(view.RowHeight >= view.TextHeight, $"{size}: compact {view.RowHeight} is below the text height {view.TextHeight}");
            Assert.True(view.RowHeight < normal);
            if (size == 13)
            {
                Assert.Equal(21, normal);
                Assert.Equal(17, view.RowHeight);
            }
        }

        window.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public async Task DefaultControl_HasTheRealHeights_WithoutFontOverrides() => await app.RunAsync(async driver =>
    {
        var view = new DiffViewControl();
        var window = Show(driver, view);
        view.Lines =
        [
            new DiffLine(DiffLineKind.HunkHeader, null, null, "@@ -1 +1 @@"),
            new DiffLine(DiffLineKind.Context, 1, 1, "Ag"),
        ];
        await driver.WaitForAsync(() => view.HasDrawnItsLines);

        var measured = new FormattedText(
            "Ag",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(Settings.UiSettings.DefaultDiffFontFamily),
            Settings.UiSettings.DefaultDiffFontSize,
            Brushes.Black).Height;
        Assert.Equal(21, view.RowHeight);
        Assert.Equal(21, view.HunkHeaderRowHeight);
        Assert.Equal(21, view.RowHeightOf(0));
        Assert.Equal(21, view.RowHeightOf(1));
        Assert.True(view.TextHeight >= measured - 0.01, $"Text height {view.TextHeight} is below the measured height {measured}");
        Assert.True(view.RowHeight >= measured);

        view.CompactLineHeight = true;
        Assert.Equal(17, view.RowHeight);
        Assert.Equal(21, view.HunkHeaderRowHeight);
        Assert.Equal(21, view.RowHeightOf(0));
        Assert.Equal(17, view.RowHeightOf(1));
        Assert.True(view.RowHeight >= measured);
        Assert.True(view.RowHeight >= view.TextHeight);

        window.Close();
    });

    [Fact]
    public async Task HunkHeaders_KeepTheNormalHeight_InCompactMode_InlineAndSideBySide() => await app.RunAsync(async driver =>
    {
        var view = CreateView();
        view.DiffFontSize = 13;
        view.CompactLineHeight = true;
        var window = Show(driver, view);
        view.Lines =
        [
            new DiffLine(DiffLineKind.FileHeader, null, null, "a.txt"),
            new DiffLine(DiffLineKind.HunkHeader, null, null, "@@ -1 +1 @@"),
            new DiffLine(DiffLineKind.Context, 1, 1, "one"),
            new DiffLine(DiffLineKind.Added, null, 2, "two"),
        ];
        await driver.WaitForAsync(() => view.HasDrawnItsLines);

        Assert.Equal(17, view.RowHeight);
        Assert.Equal(21, view.HunkHeaderRowHeight);
        Assert.Equal(17, view.RowHeightOf(0));
        Assert.Equal(21, view.RowHeightOf(1));
        Assert.Equal(17, view.RowHeightOf(2));
        Assert.Equal(17, view.RowHeightOf(3));

        view.Mode = DiffViewMode.SideBySide;
        Assert.Equal(17, view.RowHeightOf(0));
        Assert.Equal(21, view.RowHeightOf(1));
        Assert.Equal(17, view.RowHeightOf(2));
        Assert.Equal(17, view.RowHeightOf(3));

        view.CompactLineHeight = false;
        Assert.Equal(21, view.RowHeight);
        Assert.Equal(21, view.HunkHeaderRowHeight);
        Assert.Equal(21, view.RowHeightOf(0));
        Assert.Equal(21, view.RowHeightOf(1));
        Assert.Equal(21, view.RowHeightOf(2));
        Assert.Equal(21, view.RowHeightOf(3));

        window.Close();
    });

    [Fact]
    public async Task ScrollingToAMiddleRow_KeepsItsPlace_WhenCompactTurnsOnAndOff() => await app.RunAsync(async driver =>
    {
        var view = CreateView();
        view.DiffFontSize = 13;
        var window = Show(driver, view, height: 300);
        var lines = new List<DiffLine> { new(DiffLineKind.HunkHeader, null, null, "@@ -1,210 +1,210 @@") };
        lines.AddRange(Enumerable.Range(1, 210).Select(i => i == 40
            ? new DiffLine(DiffLineKind.HunkHeader, null, null, "@@ -40,5 +40,5 @@")
            : new DiffLine(DiffLineKind.Context, i, i, $"line {i}")));
        view.Lines = lines;
        await driver.WaitForAsync(() => view.HasDrawnItsLines);
        var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
        await driver.WaitForAsync(() => scroll.Extent.Height > scroll.Viewport.Height);

        const int row = 120;
        const double fraction = 0.35;
        var normal = (view.RowTop(row) + (fraction * view.RowHeightOf(row)));
        scroll.Offset = new Vector(0, normal);
        await driver.WaitForAsync(() => Math.Abs(scroll.Offset.Y - normal) < 0.01, () => $"offset {scroll.Offset.Y}, expected {normal}");

        view.CompactLineHeight = true;
        var compact = view.RowTop(row) + (fraction * view.RowHeightOf(row));
        await driver.WaitForAsync(() => Math.Abs(scroll.Offset.Y - compact) < 0.01,
            () => $"offset {scroll.Offset.Y}, expected {compact}, extent {scroll.Extent.Height}, viewport {scroll.Viewport.Height}");
        Assert.Equal(row, view.RowAt(scroll.Offset.Y));
        Assert.Equal(fraction, (scroll.Offset.Y - view.RowTop(row)) / view.RowHeightOf(row), precision: 3);

        view.CompactLineHeight = false;
        await driver.WaitForAsync(() => Math.Abs(scroll.Offset.Y - normal) < 0.01,
            () => $"offset {scroll.Offset.Y}, expected {normal}, extent {scroll.Extent.Height}, viewport {scroll.Viewport.Height}");
        Assert.Equal(row, view.RowAt(scroll.Offset.Y));
        Assert.Equal(fraction, (scroll.Offset.Y - view.RowTop(row)) / view.RowHeightOf(row), precision: 3);

        window.Close();
    });

    [Fact]
    public async Task FractionalScaling_AppliesTheAnchor_AndDoesNotOverrideALaterScroll() => await app.RunAsync(async driver =>
    {
        var view = CreateView();
        view.DiffFontSize = 13;
        var window = Show(driver, view, height: 300);
        window.SetRenderScaling(1.25);
        await driver.WaitForAsync(() => Math.Abs(window.RenderScaling - 1.25) < 0.001);
        var lines = new List<DiffLine> { new(DiffLineKind.HunkHeader, null, null, "@@ -1,200 +1,200 @@") };
        lines.AddRange(Enumerable.Range(1, 200).Select(i => new DiffLine(DiffLineKind.Context, i, i, $"line {i}")));
        view.Lines = lines;
        await driver.WaitForAsync(() => view.HasDrawnItsLines);
        var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
        await driver.WaitForAsync(() => scroll.Extent.Height > scroll.Viewport.Height);
        Assert.True(Math.Abs(scroll.Extent.Height - view.RowTop(lines.Count)) > 0.5,
            $"The layout does not round the extent at 125%: extent {scroll.Extent.Height}, layout {view.RowTop(lines.Count)}");

        const int row = 100;
        const double fraction = 0.35;
        var normal = view.RowTop(row) + (fraction * view.RowHeightOf(row));
        scroll.Offset = new Vector(0, normal);
        await driver.WaitForAsync(() => Math.Abs(scroll.Offset.Y - normal) < 0.01);

        view.CompactLineHeight = true;
        var compact = view.RowTop(row) + (fraction * view.RowHeightOf(row));
        await driver.WaitForAsync(() => Math.Abs(scroll.Offset.Y - compact) < 0.01,
            () => $"offset {scroll.Offset.Y}, expected {compact}, extent {scroll.Extent.Height}, layout {view.RowTop(lines.Count)}");

        var later = compact + 80;
        scroll.Offset = new Vector(0, later);
        driver.Window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        await driver.WaitForAsync(() => Math.Abs(scroll.Offset.Y - later) < 0.01,
            () => $"offset {scroll.Offset.Y}, expected {later}");

        window.Close();
    });

    [Fact]
    public async Task RapidCompactToggleBeforeLayout_KeepsTheScrollOffset() => await app.RunAsync(async driver =>
    {
        var view = CreateView();
        view.DiffFontSize = 13;
        var window = Show(driver, view, height: 400);
        var lines = Enumerable.Range(1, 21).Select(i => new DiffLine(DiffLineKind.Context, i, i, $"line {i}")).ToList();
        view.Lines = lines;
        await driver.WaitForAsync(() => view.HasDrawnItsLines);
        var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
        await driver.WaitForAsync(() => scroll.Extent.Height > scroll.Viewport.Height);

        scroll.Offset = new Vector(0, scroll.Extent.Height);
        await driver.WaitForAsync(() => scroll.Offset.Y > 0
            && Math.Abs(scroll.Offset.Y - (scroll.Extent.Height - scroll.Viewport.Height)) < 0.5);
        var before = scroll.Offset.Y;
        var row = view.RowAt(before);
        var fraction = (before - view.RowTop(row)) / view.RowHeightOf(row);

        view.CompactLineHeight = true;
        view.CompactLineHeight = false;
        driver.Window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        await driver.WaitForAsync(() => Math.Abs(view.RowHeight - 21) < 0.01
            && Math.Abs(scroll.Extent.Height - view.RowTop(lines.Count)) < 1,
            () => $"offset {scroll.Offset.Y}, extent {scroll.Extent.Height}, layout {view.RowTop(lines.Count)}");
        Assert.True(Math.Abs(scroll.Offset.Y - before) < 0.01, $"Offset moved from {before} to {scroll.Offset.Y}");
        Assert.Equal(row, view.RowAt(scroll.Offset.Y));
        Assert.Equal(fraction, (scroll.Offset.Y - view.RowTop(row)) / view.RowHeightOf(row), precision: 3);

        scroll.Offset = new Vector(0, 10);
        driver.Window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        await driver.WaitForAsync(() => Math.Abs(scroll.Offset.Y - 10) < 0.01, () => $"offset {scroll.Offset.Y}");
        window.Close();
    });

    [Fact]
    public async Task ViewportShrinkDuringCompactToggle_KeepsTheTopRow() => await app.RunAsync(async driver =>
    {
        var view = CreateView();
        view.DiffFontSize = 13;
        var window = Show(driver, view, height: 400);
        var lines = Enumerable.Range(1, 21).Select(i => new DiffLine(DiffLineKind.Context, i, i, $"line {i}")).ToList();
        view.Lines = lines;
        await driver.WaitForAsync(() => view.HasDrawnItsLines);
        var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
        await driver.WaitForAsync(() => scroll.Extent.Height > scroll.Viewport.Height);
        scroll.Offset = new Vector(0, 30);
        await driver.WaitForAsync(() => Math.Abs(scroll.Offset.Y - 30) < 0.01);

        var row = view.RowAt(30);
        var fraction = (30 - view.RowTop(row)) / view.RowHeightOf(row);
        window.Height = 250;
        view.CompactLineHeight = true;
        var target = view.RowTop(row) + (fraction * view.RowHeightOf(row));
        await driver.WaitForAsync(() => scroll.Viewport.Height < 350 && Math.Abs(scroll.Offset.Y - target) < 0.01,
            () => $"offset {scroll.Offset.Y}, target {target}, viewport {scroll.Viewport.Height}, extent {scroll.Extent.Height}");

        Assert.Equal(row, view.RowAt(scroll.Offset.Y));
        Assert.Equal(fraction, (scroll.Offset.Y - view.RowTop(row)) / view.RowHeightOf(row), precision: 3);
        window.Close();
    });

    [Fact]
    public async Task CompactMakingContentShorterThanViewport_ClearsTheAnchor_WithoutAJump() => await app.RunAsync(async driver =>
    {
        var view = CreateView();
        view.DiffFontSize = 13;
        var window = Show(driver, view, height: 400);
        var lines = Enumerable.Range(1, 21).Select(i => new DiffLine(DiffLineKind.Context, i, i, $"line {i}")).ToList();
        view.Lines = lines;
        await driver.WaitForAsync(() => view.HasDrawnItsLines);
        var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
        await driver.WaitForAsync(() => scroll.Extent.Height > scroll.Viewport.Height);

        scroll.Offset = new Vector(0, scroll.Extent.Height);
        await driver.WaitForAsync(() => scroll.Offset.Y > 0
            && Math.Abs(scroll.Offset.Y - (scroll.Extent.Height - scroll.Viewport.Height)) < 0.5,
            () => $"offset {scroll.Offset.Y}, extent {scroll.Extent.Height}, viewport {scroll.Viewport.Height}");

        view.CompactLineHeight = true;
        await driver.WaitForAsync(() => scroll.Offset.Y < 0.01
            && scroll.Extent.Height <= Math.Max(view.RowTop(lines.Count), scroll.Viewport.Height) + 1,
            () => $"offset {scroll.Offset.Y}, extent {scroll.Extent.Height}, viewport {scroll.Viewport.Height}, layout {view.RowTop(lines.Count)}");

        view.CompactLineHeight = false;
        await driver.WaitForAsync(() => Math.Abs(view.RowHeight - 21) < 0.01
            && Math.Abs(scroll.Extent.Height - view.RowTop(lines.Count)) < 1,
            () => $"offset {scroll.Offset.Y}, extent {scroll.Extent.Height}, layout {view.RowTop(lines.Count)}");
        Assert.True(scroll.Offset.Y < 0.01, $"The old place came back: offset {scroll.Offset.Y}");

        scroll.Offset = new Vector(0, 10);
        await driver.WaitForAsync(() => Math.Abs(scroll.Offset.Y - 10) < 0.01, () => $"offset {scroll.Offset.Y}");

        window.Close();
    });

    [Fact]
    public async Task TogglingCompact_KeepsTheCurrentChangeGroup() => await app.RunAsync(async driver =>
    {
        var view = CreateView();
        view.DiffFontSize = 13;
        var window = Show(driver, view, height: 400);
        view.Lines =
        [
            new DiffLine(DiffLineKind.HunkHeader, null, null, "@@ -1,7 +1,5 @@"),
            new DiffLine(DiffLineKind.Context, 1, 1, "one"),
            new DiffLine(DiffLineKind.Added, null, 2, "two"),
            new DiffLine(DiffLineKind.Context, 3, 2, "three"),
            new DiffLine(DiffLineKind.Removed, 4, null, "four"),
            new DiffLine(DiffLineKind.Context, 5, 3, "five"),
            new DiffLine(DiffLineKind.Added, null, 4, "six"),
            new DiffLine(DiffLineKind.Context, 7, 5, "seven"),
        ];
        await driver.WaitForAsync(() => view.HasDrawnItsLines);

        Assert.Null(view.CurrentChange);
        view.GoToNextChange();
        Assert.Equal((2, 1), view.CurrentChange);
        Assert.False(view.CanGoToPreviousChange);
        Assert.True(view.CanGoToNextChange);
        view.GoToNextChange();
        Assert.Equal((4, 1), view.CurrentChange);
        Assert.True(view.CanGoToPreviousChange);
        Assert.True(view.CanGoToNextChange);

        view.CompactLineHeight = true;
        Assert.Equal((4, 1), view.CurrentChange);
        Assert.True(view.CanGoToPreviousChange);
        Assert.True(view.CanGoToNextChange);

        view.GoToNextChange();
        Assert.Equal((6, 1), view.CurrentChange);
        Assert.True(view.CanGoToPreviousChange);
        Assert.False(view.CanGoToNextChange);
        view.GoToPreviousChange();
        Assert.Equal((4, 1), view.CurrentChange);

        view.CompactLineHeight = false;
        Assert.Equal((4, 1), view.CurrentChange);
        Assert.True(view.CanGoToPreviousChange);
        Assert.True(view.CanGoToNextChange);

        window.Close();
    });

    [Fact]
    public async Task CompactToggleAndFontChange_ClearHunkTargetsAndTooltip_BeforeTheNextRender() => await app.RunAsync(async driver =>
    {
        var view = CreateView();
        view.DiffFontSize = 13;
        view.SelectsLines = true;
        view.ShowHunkButtons = true;
        view.Hunks = [new HunkItem(0, "Stage hunk"), new HunkItem(1, "Stage hunk")];
        view.DiscardHunkBlockedReason = "Discard is blocked for this test";
        var window = Show(driver, view, height: 400);
        view.Lines =
        [
            new DiffLine(DiffLineKind.HunkHeader, null, null, "@@ -1,5 +1,5 @@"),
            new DiffLine(DiffLineKind.Context, 1, 1, "one"),
            new DiffLine(DiffLineKind.Context, 2, 2, "two"),
            new DiffLine(DiffLineKind.Context, 3, 3, "three"),
            new DiffLine(DiffLineKind.Context, 4, 4, "four"),
            new DiffLine(DiffLineKind.Context, 5, 5, "five"),
            new DiffLine(DiffLineKind.HunkHeader, null, null, "@@ -6,2 +6,2 @@"),
            new DiffLine(DiffLineKind.Context, 6, 6, "six"),
        ];
        var staged = 0;
        var discarded = 0;
        view.StageHunkRequested += (_, _) => staged++;
        view.DiscardHunkRequested += (_, _) => discarded++;
        await driver.WaitForAsync(() => view.HasDrawnItsLines && view.HunkButtonRects.Count == 4);

        var canvas = view.GetVisualDescendants().OfType<DiffCanvas>().Single();
        var target = WindowDriver.WindowOf(canvas);
        Point WindowPoint(Rect rect) => canvas.TranslatePoint(new Point(rect.X + (rect.Width / 2), rect.Y + (rect.Height / 2)), target)!.Value;
        void Click(Point point)
        {
            target.MouseMove(point);
            target.MouseDown(point, MouseButton.Left);
            target.MouseUp(point, MouseButton.Left);
        }

        var oldStage = view.HunkButtonRects[^2];
        var oldDiscard = view.HunkButtonRects[^1];
        Click(WindowPoint(oldStage));
        Assert.Equal(1, staged);
        Assert.Equal(0, discarded);
        target.MouseMove(WindowPoint(oldDiscard));
        await driver.WaitForAsync(() => ToolTip.GetIsOpen(canvas), () => $"tip '{ToolTip.GetTip(canvas)}' is not open");
        Assert.Equal("Discard is blocked for this test", ToolTip.GetTip(canvas));

        view.CompactLineHeight = true;
        Assert.Empty(view.HunkButtonRects);
        Assert.False(ToolTip.GetIsOpen(canvas));
        Assert.Null(ToolTip.GetTip(canvas));
        Click(WindowPoint(oldStage));
        Assert.Equal(1, staged);
        Assert.Equal(0, discarded);
        await driver.WaitForAsync(() => view.HunkButtonRects.Count == 4 && view.HunkButtonRects[^1].Y < oldDiscard.Y - 1,
            () => $"{view.HunkButtonRects.Count} targets, old {oldDiscard}");

        var compactStage = view.HunkButtonRects[^2];
        var compactDiscard = view.HunkButtonRects[^1];
        target.MouseMove(WindowPoint(compactDiscard));
        await driver.WaitForAsync(() => ToolTip.GetIsOpen(canvas), () => $"tip '{ToolTip.GetTip(canvas)}' is not open");
        Assert.Equal("Discard is blocked for this test", ToolTip.GetTip(canvas));

        view.DiffFontSize = 17;
        Assert.Empty(view.HunkButtonRects);
        Assert.False(ToolTip.GetIsOpen(canvas));
        Assert.Null(ToolTip.GetTip(canvas));
        Click(WindowPoint(compactStage));
        Assert.Equal(1, staged);
        Assert.Equal(0, discarded);
        await driver.WaitForAsync(() => view.HunkButtonRects.Count == 4 && Math.Abs(view.HunkButtonRects[^1].Y - compactDiscard.Y) > 1,
            () => $"{view.HunkButtonRects.Count} targets, old {compactDiscard}");
        window.Close();
    });

    [Fact]
    public async Task PendingAnchor_DoesNotOverrideNavigationOrANewUserScroll() => await app.RunAsync(async driver =>
    {
        var lines = new List<DiffLine> { new(DiffLineKind.HunkHeader, null, null, "@@ -1,200 +1,200 @@") };
        lines.AddRange(Enumerable.Range(1, 200).Select(i => i is 20 or 80 or 150
            ? new DiffLine(DiffLineKind.Added, null, i, $"change {i}")
            : new DiffLine(DiffLineKind.Context, i, i, $"line {i}")));

        var view = CreateView();
        view.DiffFontSize = 13;
        var window = Show(driver, view, height: 300);
        view.Lines = lines;
        await driver.WaitForAsync(() => view.HasDrawnItsLines);
        var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
        await driver.WaitForAsync(() => scroll.Extent.Height > scroll.Viewport.Height);
        view.GoToNextChange();
        Assert.Equal((20, 1), view.CurrentChange);

        view.CompactLineHeight = true;
        view.GoToNextChange();
        Assert.Equal((80, 1), view.CurrentChange);
        var expected = view.RowTop(77);
        await driver.WaitForAsync(() => Math.Abs(scroll.Offset.Y - expected) < 0.01
            && Math.Abs(scroll.Extent.Height - view.RowTop(lines.Count)) < 1,
            () => $"offset {scroll.Offset.Y}, expected {expected}, extent {scroll.Extent.Height}");
        Assert.Equal((80, 1), view.CurrentChange);
        Assert.True(view.CanGoToPreviousChange);
        Assert.True(view.CanGoToNextChange);
        window.Close();

        var scrolled = CreateView();
        scrolled.DiffFontSize = 13;
        var second = Show(driver, scrolled, height: 300);
        scrolled.Lines = lines;
        await driver.WaitForAsync(() => scrolled.HasDrawnItsLines);
        var scroll2 = scrolled.GetVisualDescendants().OfType<ScrollViewer>().Single();
        await driver.WaitForAsync(() => scroll2.Extent.Height > scroll2.Viewport.Height);
        scroll2.Offset = new Vector(0, 500);
        await driver.WaitForAsync(() => Math.Abs(scroll2.Offset.Y - 500) < 0.01);

        scrolled.CompactLineHeight = true;
        scroll2.Offset = new Vector(0, 1000);
        second.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        await driver.WaitForAsync(() => Math.Abs(scrolled.RowHeight - 17) < 0.01
            && Math.Abs(scroll2.Extent.Height - scrolled.RowTop(lines.Count)) < 1,
            () => $"offset {scroll2.Offset.Y}, extent {scroll2.Extent.Height}, layout {scrolled.RowTop(lines.Count)}");
        Assert.True(Math.Abs(scroll2.Offset.Y - 1000) < 0.01, $"The anchor overrode the scroll: {scroll2.Offset.Y}");
        second.Close();
    });

    [Fact]
    public async Task ExplicitScrollToUpcomingMaximum_CancelsPendingAnchor() => await app.RunAsync(async driver =>
    {
        var view = CreateView();
        view.DiffFontSize = 13;
        var window = Show(driver, view, height: 300);
        var lines = Enumerable.Range(1, 40).Select(i => new DiffLine(DiffLineKind.Context, i, i, $"line {i}")).ToList();
        view.Lines = lines;
        await driver.WaitForAsync(() => view.HasDrawnItsLines);
        var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
        await driver.WaitForAsync(() => scroll.Extent.Height > scroll.Viewport.Height);
        scroll.Offset = new Vector(0, 400);
        await driver.WaitForAsync(() => Math.Abs(scroll.Offset.Y - 400) < 0.01);
        var anchorRow = view.RowAt(400);
        var anchorFraction = (400 - view.RowTop(anchorRow)) / view.RowHeightOf(anchorRow);

        view.CompactLineHeight = true;
        var upcoming = view.RowTop(lines.Count) - scroll.Viewport.Height;
        var anchorTarget = view.RowTop(anchorRow) + (anchorFraction * view.RowHeightOf(anchorRow));
        Assert.True(upcoming > 0 && Math.Abs(anchorTarget - upcoming) > 1, $"anchor {anchorTarget}, upcoming {upcoming}");
        scroll.Offset = new Vector(0, upcoming);
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        await driver.WaitForAsync(() => Math.Abs(view.RowHeight - 17) < 0.01
            && Math.Abs(scroll.Extent.Height - view.RowTop(lines.Count)) < 1,
            () => $"offset {scroll.Offset.Y}, extent {scroll.Extent.Height}, layout {view.RowTop(lines.Count)}");
        Assert.True(Math.Abs(scroll.Offset.Y - upcoming) < 0.01,
            $"The anchor overrode the explicit scroll: {scroll.Offset.Y} instead of {upcoming} (anchor target {anchorTarget})");
        window.Close();
    });

    [Fact]
    public async Task ExpandingFittingCompactDiff_KeepsTheLastChangeVisibleAtOffsetZero() => await app.RunAsync(async driver =>
    {
        var view = CreateView();
        view.DiffFontSize = 13;
        view.CompactLineHeight = true;
        var window = Show(driver, view, height: 400);
        var lines = Enumerable.Range(0, 20).Select(i => i == 19
            ? new DiffLine(DiffLineKind.Added, null, 19, "last change")
            : new DiffLine(DiffLineKind.Context, i + 1, i + 1, $"line {i}")).ToList();
        view.Lines = lines;
        await driver.WaitForAsync(() => view.HasDrawnItsLines);
        var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
        Assert.True(view.RowTop(lines.Count) <= scroll.Viewport.Height, "The compact diff must fit the viewport.");

        view.GoToNextChange();
        Assert.Equal((19, 1), view.CurrentChange);
        Assert.True(scroll.Offset.Y < 0.01);
        AssertRowVisible(view, scroll, 19);
        Assert.False(view.CanGoToPreviousChange);
        Assert.False(view.CanGoToNextChange);

        view.CompactLineHeight = false;
        await driver.WaitForAsync(() => view.CurrentChange == (19, 1) && RowVisible(view, scroll, 19),
            () => $"current {view.CurrentChange}, offset {scroll.Offset.Y}, row {view.RowTop(19)}, viewport {scroll.Viewport.Height}");
        Assert.True(view.RowTop(lines.Count) > scroll.Viewport.Height, "The normal-height diff must need scrolling.");
        Assert.True(scroll.Offset.Y > 0.01, "The view must scroll to keep the last change visible.");
        window.Close();
    });

    [Fact]
    public async Task ExpandingCompactDiff_KeepsTheCurrentChangeVisible() => await app.RunAsync(async driver =>
    {
        var view = CreateView();
        view.DiffFontSize = 13;
        view.CompactLineHeight = true;
        var window = Show(driver, view, height: 300);
        var lines = new List<DiffLine> { new(DiffLineKind.HunkHeader, null, null, "@@ -1,200 +1,200 @@") };
        lines.AddRange(Enumerable.Range(1, 200).Select(i => i is 50 or 120 or 198
            ? new DiffLine(DiffLineKind.Added, null, i, $"change {i}")
            : new DiffLine(DiffLineKind.Context, i, i, $"line {i}")));
        view.Lines = lines;
        await driver.WaitForAsync(() => view.HasDrawnItsLines);
        var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
        await driver.WaitForAsync(() => scroll.Extent.Height > scroll.Viewport.Height);
        Assert.True(view.RowTop(lines.Count) > scroll.Viewport.Height + 100, "The diff must not fit the viewport.");

        view.GoToNextChange();
        view.GoToNextChange();
        view.GoToNextChange();
        Assert.Equal((198, 1), view.CurrentChange);
        Assert.False(view.CanGoToNextChange);
        Assert.True(view.CanGoToPreviousChange);
        AssertRowVisible(view, scroll, 198);

        view.CompactLineHeight = false;
        await driver.WaitForAsync(() => view.CurrentChange == (198, 1) && RowVisible(view, scroll, 198),
            () => $"{view.CurrentChange}, offset {scroll.Offset.Y}, row {view.RowTop(198)}, viewport {scroll.Viewport.Height}");
        Assert.True(view.CanGoToPreviousChange);
        Assert.False(view.CanGoToNextChange);

        view.CompactLineHeight = true;
        await driver.WaitForAsync(() => view.CurrentChange == (198, 1) && RowVisible(view, scroll, 198),
            () => $"{view.CurrentChange}, offset {scroll.Offset.Y}, row {view.RowTop(198)}, viewport {scroll.Viewport.Height}");
        Assert.True(view.CanGoToPreviousChange);
        Assert.False(view.CanGoToNextChange);

        window.Close();
    });

    [Fact]
    public async Task ChangeNavigation_UsesTheCompactAndNormalRowHeights() => await app.RunAsync(async driver =>
    {
        var view = CreateView();
        view.DiffFontSize = 13;
        view.CompactLineHeight = true;
        var window = Show(driver, view, height: 300);
        var lines = new List<DiffLine> { new(DiffLineKind.HunkHeader, null, null, "@@ -1,200 +1,200 @@") };
        lines.AddRange(Enumerable.Range(1, 200).Select(i => i == 100
            ? new DiffLine(DiffLineKind.Added, null, i, "changed")
            : new DiffLine(DiffLineKind.Context, i, i, $"line {i}")));
        view.Lines = lines;
        await driver.WaitForAsync(() => view.HasDrawnItsLines);
        var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
        await driver.WaitForAsync(() => scroll.Extent.Height > scroll.Viewport.Height);

        view.GoToNextChange();
        var compact = view.RowTop(97);
        await driver.WaitForAsync(() => Math.Abs(scroll.Offset.Y - compact) < 0.01, () => $"offset {scroll.Offset.Y}, expected {compact}");

        scroll.Offset = default;
        await driver.WaitForAsync(() => scroll.Offset.Y == 0);
        view.CompactLineHeight = false;
        await driver.WaitForAsync(() => Math.Abs(scroll.Extent.Height - view.RowTop(lines.Count)) < 0.5);
        view.GoToNextChange();
        var normal = view.RowTop(97);
        await driver.WaitForAsync(() => Math.Abs(scroll.Offset.Y - normal) < 0.01, () => $"offset {scroll.Offset.Y}, expected {normal}");
        Assert.True(normal > compact);

        window.Close();
    });

    [Fact]
    public async Task CompactOption_InTheDiffOptionsMenu_SavesAndAppliesToEveryDiff()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", string.Concat(Enumerable.Range(1, 20).Select(i => $"line {i}\n")));
        repo.Commit("Add a file");
        repo.WriteFile("a.txt", "changed first line\n" + string.Concat(Enumerable.Range(2, 19).Select(i => $"line {i}\n")));

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var pane = driver.Find<DiffPane>("DiffGrid");
            var paneView = pane.FindControl<DiffViewControl>("DiffView")!;
            await driver.WaitForAsync(() => tab.CommitDetails.DiffLines is not null && paneView.HasDrawnItsLines);
            Assert.False(driver.ViewModel.Diff.CompactLineHeight);
            Assert.False(paneView.CompactLineHeight);

            var toolbar = pane.GetVisualDescendants().OfType<DiffToolbar>().Single();
            var button = OptionsButton(toolbar);
            Assert.True(button.Focus(NavigationMethod.Tab));
            driver.Press(PhysicalKey.Space);
            var flyout = (Flyout)button.Flyout!;
            var options = ((Panel)flyout.Content!).Children.OfType<CheckBox>().ToList();
            Assert.Equal(3, options.Count);
            Assert.Equal("Ignore line ending changes", options[0].Content);
            Assert.Equal("Ignore whitespace changes", options[1].Content);
            var compact = options[2];
            Assert.Equal("Compact line height", compact.Content);
            Assert.Equal("Compact line height", AutomationProperties.GetName(compact));
            Assert.False(string.IsNullOrWhiteSpace(ToolTip.GetTip(compact) as string));
            await driver.WaitForAsync(() => options[0].IsFocused);
            driver.Press(PhysicalKey.Tab);
            driver.Press(PhysicalKey.Tab);
            await driver.WaitForAsync(() => compact.IsFocused);
            driver.Press(PhysicalKey.Space);

            await driver.WaitForAsync(() => driver.ViewModel.Diff.CompactLineHeight && compact.IsChecked == true);
            Assert.True(paneView.CompactLineHeight);
            Assert.Contains("\"diffCompactLineHeight\": true", File.ReadAllText(Path.Combine(HeadlessApp.ProfileFolder, "settings.json")), StringComparison.OrdinalIgnoreCase);
            Assert.Equal("Diff options", AutomationProperties.GetName(button));
            driver.Press(PhysicalKey.Escape);
            await driver.WaitForAsync(() => !flyout.IsOpen);

            tab.ShowWorkspace(changes: true);
            await driver.WaitForAsync(() => tab.UnstagedChanges.Count == 1);
            driver.Find<ListBox>("UnstagedChangesList").SelectedIndex = 0;
            var changesView = driver.Find<DiffViewControl>("ChangesDiffView");
            await driver.WaitForAsync(() => tab.ChangesDiffLines is not null && changesView.HasDrawnItsLines);
            Assert.True(changesView.CompactLineHeight);
            Assert.Equal(17, changesView.RowHeight);
        });

        await app.RunAsync(async driver =>
        {
            Assert.True(driver.ViewModel.Diff.CompactLineHeight);
            var tab = await driver.OpenAsync(repo, commits: 1);
            var pane = driver.Find<DiffPane>("DiffGrid");
            var paneView = pane.FindControl<DiffViewControl>("DiffView")!;
            await driver.WaitForAsync(() => tab.CommitDetails.DiffLines is not null && paneView.HasDrawnItsLines);
            Assert.True(paneView.CompactLineHeight);
            Assert.True(driver.Find<DiffViewControl>("ChangesDiffView").CompactLineHeight);

            var toolbar = pane.GetVisualDescendants().OfType<DiffToolbar>().Single();
            var button = OptionsButton(toolbar);
            Assert.True(button.Focus(NavigationMethod.Tab));
            driver.Press(PhysicalKey.Space);
            var flyout = (Flyout)button.Flyout!;
            var compact = ((Panel)flyout.Content!).Children.OfType<CheckBox>().Single(option => Equals(option.Content, "Compact line height"));
            Assert.True(compact.IsChecked);
            driver.Press(PhysicalKey.Escape);
            await driver.WaitForAsync(() => !flyout.IsOpen);
        }, preserveProfile: true);
    }

    [Fact]
    public async Task OldSettingsWithSideBySide_LoadInThatMode_WithCompactOff()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("Add a file");

        await app.RunAsync(async driver => await Task.CompletedTask);
        File.WriteAllText(Path.Combine(HeadlessApp.ProfileFolder, "settings.json"), """{ "ui": { "diffViewMode": "SideBySide" } }""");
        await app.RunAsync(async driver =>
        {
            Assert.Equal(DiffViewMode.SideBySide, driver.ViewModel.Diff.Mode);
            Assert.False(driver.ViewModel.Diff.CompactLineHeight);
            var tab = await driver.OpenAsync(repo, commits: 1);
            var pane = driver.Find<DiffPane>("DiffGrid");
            var view = pane.FindControl<DiffViewControl>("DiffView")!;
            await driver.WaitForAsync(() => tab.CommitDetails.DiffLines is not null && view.HasDrawnItsLines);
            Assert.Equal(DiffViewMode.SideBySide, view.Mode);
            Assert.False(view.CompactLineHeight);
            Assert.Equal(21, view.RowHeight);
        }, preserveProfile: true);
    }

    [Fact]
    public async Task ClickingAndMovingTheSelectionInChanges_UsesTheCompactRowHeights() => await app.RunAsync(async driver =>
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", string.Concat(Enumerable.Range(1, 60).Select(i => $"line {i}\n")));
        repo.Commit("Add a file");
        repo.WriteFile("a.txt", string.Concat(Enumerable.Range(1, 60).Select(i => i == 10 ? "changed line 10\n" : $"line {i}\n")));

        driver.ViewModel.Diff.CompactLineHeight = true;
        var tab = await driver.OpenAsync(repo, commits: 1);
        tab.ShowWorkspace(changes: true);
        await driver.WaitForAsync(() => tab.UnstagedChanges.Count == 1);
        driver.Find<ListBox>("UnstagedChangesList").SelectedIndex = 0;
        var view = driver.Find<DiffViewControl>("ChangesDiffView");
        await driver.WaitForAsync(() => tab.ChangesDiffLines is not null && view.HasDrawnItsLines && view.CompactLineHeight);
        Assert.Equal(17, view.RowHeight);
        Assert.Equal(21, view.HunkHeaderRowHeight);
        Assert.Equal(DiffLineKind.HunkHeader, tab.ChangesDiffLines![0].Kind);
        var target = tab.ChangesDiffLines!.ToList().FindIndex(line => line.Kind == DiffLineKind.Added && line.Text == "changed line 10");
        Assert.True(target > 1);
        var expectedY = view.HunkHeaderRowHeight + ((target - 1) * view.RowHeight) + (view.RowHeight / 2);
        Assert.Equal(expectedY, view.RowTop(target) + (view.RowHeightOf(target) / 2), precision: 3);
        var point = view.TranslatePoint(new Point(120, expectedY), driver.Window)!.Value;
        driver.Window.MouseMove(point);
        driver.Window.MouseDown(point, MouseButton.Left);
        driver.Window.MouseUp(point, MouseButton.Left);

        await driver.WaitForAsync(() => view.SelectedLineIndexes.Count == 1, () => $"selected {string.Join(',', view.SelectedLineIndexes)}");
        Assert.Equal(target, view.SelectedLineIndexes.Single());
        await driver.WaitForAsync(() => tab.SelectedWorkingDiffLinesCount == 1);

        driver.Press(PhysicalKey.ArrowDown);
        await driver.WaitForAsync(() => view.SelectedLineIndexes.SingleOrDefault() == target + 1,
            () => $"selected {string.Join(',', view.SelectedLineIndexes)}");
    });

    private static DiffViewControl CreateView() => new()
    {
        DiffTypeface = new Typeface(Settings.UiSettings.DefaultDiffFontFamily),
    };

    private static bool RowVisible(DiffViewControl view, ScrollViewer scroll, int row)
    {
        var top = view.RowTop(row);
        return top >= scroll.Offset.Y - 0.01
            && top + view.RowHeightOf(row) <= scroll.Offset.Y + scroll.Viewport.Height + 0.01;
    }

    private static void AssertRowVisible(DiffViewControl view, ScrollViewer scroll, int row) =>
        Assert.True(RowVisible(view, scroll, row),
            $"Row {row} at {view.RowTop(row)} is not visible in [{scroll.Offset.Y}, {scroll.Offset.Y + scroll.Viewport.Height}]");

    private static Window Show(WindowDriver driver, DiffViewControl view, double height = 400)
    {
        var window = new Window { Width = 600, Height = height, Content = view };
        window.Show(driver.Window);
        return window;
    }

    private static Button OptionsButton(DiffToolbar toolbar) =>
        toolbar.Children.OfType<Button>().Single(button => button.Name == "OptionsButton");
}
