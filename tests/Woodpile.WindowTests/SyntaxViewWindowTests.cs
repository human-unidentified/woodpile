using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.Highlighting;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.App.Syntax;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

/// <summary>Counts what the diff view asks for while the user looks at a diff.</summary>
[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class SyntaxViewWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task Scroll_Mode_Theme_AndOtherLines_ParseNothingAgain()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.cs", Text(500));
        await app.RunAsync(async driver =>
        {
            var view = new ViewUnderTest(driver, repo);
            var lines = view.Attach("a.cs", 500);
            view.Control.Lines = lines;
            await view.DelayEndsAsync();
            await driver.WaitForAsync(() => view.Control.ColoredTextCount > 0);
            var visible = view.Control.ColoredTextCount;
            var mappings = view.Counts.ColorMappings;
            Assert.InRange(visible, 1, 30);
            Assert.Equal(view.Counts.ExpectedColorMappings, mappings);

            // Only the rows that come on screen get their texts.
            var scroll = view.Control.GetVisualDescendants().OfType<ScrollViewer>().Single();
            var rowHeight = scroll.Extent.Height / 500;
            scroll.Offset = new Vector(0, 3 * rowHeight);
            await driver.WaitForAsync(() => view.Control.ColoredTextCount > visible);
            Assert.InRange(view.Control.ColoredTextCount, visible + 1, visible + 4);
            view.AssertNoNewWork(mappings);

            // The new mode drops all texts, so a count over zero is a new draw.
            view.Control.Mode = DiffViewMode.SideBySide;
            await driver.WaitForAsync(() => view.Control.ColoredTextCount > 0);
            view.AssertNoNewWork(mappings);

            // The color of "int" in LightPlus and in DarkPlus. The dark one is made lighter: the theme color
            // is below 4.5:1 on an added row.
            var lightKeyword = new SyntaxColor(0x00, 0x00, 0xFF);
            var darkKeyword = new SyntaxColor(0x5E, 0xA1, 0xD8);
            Assert.Contains(lightKeyword, view.Control.DrawnSyntaxColors);
            Assert.DoesNotContain(darkKeyword, view.Control.DrawnSyntaxColors);

            var application = Application.Current!;
            var theme = application.RequestedThemeVariant;
            try
            {
                application.RequestedThemeVariant = ThemeVariant.Dark;
                await driver.WaitForAsync(() => view.Control.DrawnSyntaxColors.Contains(darkKeyword));
                Assert.DoesNotContain(lightKeyword, view.Control.DrawnSyntaxColors);
                view.AssertNoNewWork(mappings);
            }
            finally
            {
                application.RequestedThemeVariant = theme;
            }

            // Another tab and back: the view gets other lines and then the same lines.
            view.Control.Lines = [new DiffLine(DiffLineKind.Context, 1, 1, "other tab")];
            await driver.WaitForAsync(() => view.Control.ColoredTextCount == 0);
            view.Control.Lines = lines;
            await driver.WaitForAsync(() => view.Control.ColoredTextCount > 0);
            view.AssertNoNewWork(mappings);
        });
    }

    [Fact]
    public async Task KeywordOnAChangedWord_GetsItsOwnReadableColor_InTheDarkTheme()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.cs", Text(2));
        await app.RunAsync(async driver =>
        {
            var view = new ViewUnderTest(driver, repo);
            var application = Application.Current!;
            var theme = application.RequestedThemeVariant;
            try
            {
                application.RequestedThemeVariant = ThemeVariant.Dark;
                var normal = new SyntaxColor(0x5E, 0xA1, 0xD8);
                var onMark = new SyntaxColor(0x84, 0xB7, 0xE1);

                // The first "int" is new in its line, so it is on a mark. The second one is not.
                view.Control.Lines = view.Attach(
                    "a.cs",
                    [
                        new DiffLine(DiffLineKind.Removed, 1, null, "value1 = 1;"),
                        new DiffLine(DiffLineKind.Added, null, 1, "int value1 = 1;"),
                        new DiffLine(DiffLineKind.Context, 2, 2, "int value2 = 2;"),
                    ]);
                await view.DelayEndsAsync();
                await driver.WaitForAsync(() => view.Control.DrawnSyntaxColors.Contains(onMark));
                Assert.Contains(normal, view.Control.DrawnSyntaxColors);
                Assert.True(view.Control.TryFindResource("WpAddWordBgBrush", ThemeVariant.Dark, out var resource));
                var mark = Assert.IsAssignableFrom<ISolidColorBrush>(resource).Color;
                var contrast = AccentColors.Contrast(new Rgb(onMark.Red, onMark.Green, onMark.Blue), new Rgb(mark.R, mark.G, mark.B));
                Assert.True(contrast >= 4.5, $"{contrast:0.00}:1 on a mark");

                // Without the changed line there is no mark, and only the normal color.
                view.Control.Lines = view.Attach("a.cs", [new DiffLine(DiffLineKind.Context, 2, 2, "int value2 = 2;")]);
                await view.DelayEndsAsync();
                await driver.WaitForAsync(() => view.Control.DrawnSyntaxColors.Contains(normal));
                Assert.DoesNotContain(onMark, view.Control.DrawnSyntaxColors);
            }
            finally
            {
                application.RequestedThemeVariant = theme;
            }
        });
    }

    [Fact]
    public async Task HiddenView_RemovedView_AndClosedDiff_DropTheirRequest()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.cs", Text(5));
        await app.RunAsync(async driver =>
        {
            var view = new ViewUnderTest(driver, repo);
            var lines = view.Attach("a.cs", 5);
            view.Control.Lines = lines;
            await view.RequestedAsync();

            // A parent of the view is hidden, as a page of the window is.
            view.Host.IsVisible = false;
            Assert.False(view.Delay.IsEnabled);

            view.Host.IsVisible = true;
            await view.RequestedAsync();

            view.Host.Child = null;
            Assert.False(view.Delay.IsEnabled);

            view.Host.Child = view.Control;
            await view.RequestedAsync();

            // A closed tab: the view gets no lines.
            view.Control.Lines = null;
            Assert.False(view.Delay.IsEnabled);
            Assert.Equal(0, view.Counts.Loads);
        });
    }

    [Fact]
    public async Task CoveredView_AsksForNothing_UntilItIsUncovered()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.cs", Text(5));
        await app.RunAsync(async driver =>
        {
            var view = new ViewUnderTest(driver, repo);
            view.Control.IsCovered = true;
            view.Control.Lines = view.Attach("a.cs", 5);
            await driver.WaitForAsync(() => view.Control.HasDrawnItsLines);
            Assert.Equal(0, view.Timers);

            view.Control.IsCovered = false;
            await view.RequestedAsync();

            view.Control.IsCovered = true;
            Assert.False(view.Delay.IsEnabled);
        });
    }

    private static string Text(int lines) =>
        string.Concat(Enumerable.Range(1, lines).Select(i => $"int value{i} = {i};\n"));

    private sealed class ViewUnderTest
    {
        private readonly WindowDriver _driver;
        private readonly TempRepo _repo;
        private readonly InlineUiDispatcher _ui = new();
        private readonly SyntaxService _service;

        public ViewUnderTest(WindowDriver driver, TempRepo repo)
        {
            _driver = driver;
            _repo = repo;
            _service = new SyntaxService(_ui, Counts, _ => { });
            Host = new Border { Child = Control };
            new Window { Width = 600, Height = 300, Content = Host }.Show(driver.Window);
        }

        public SyntaxCounts Counts { get; } = new();

        public DiffViewControl Control { get; } = new();

        public Border Host { get; }

        public InlineUiTimer Delay => Assert.Single(_ui.Timers);

        // The service makes its timer at the first request.
        public int Timers => _ui.Timers.Count;

        // A diff of a new file. It reads the disk only, so it needs no git.
        public IReadOnlyList<DiffLine> Attach(string path, int lines) => Attach(
            path,
            Enumerable.Range(1, lines)
                .Select(i => new DiffLine(DiffLineKind.Added, null, i, $"int value{i} = {i};"))
                .ToArray());

        public IReadOnlyList<DiffLine> Attach(string path, IReadOnlyList<DiffLine> lines) => _service.Attach(
            new SyntaxRepository(_repo.RepoPath, Runner: null!),
            lines,
            [SyntaxFileSource.Untracked(_repo.RepoPath, path)]);

        public Task RequestedAsync() => _driver.WaitForAsync(() => _ui.Timers.Count == 1 && _ui.Timers[0].IsEnabled);

        public async Task DelayEndsAsync()
        {
            await RequestedAsync();
            Delay.Tick();
            await _ui.WaitForObservedAsync();
        }

        public void AssertNoNewWork(int colorMappings)
        {
            Assert.False(Delay.IsEnabled);
            Assert.Equal((1, 1, colorMappings), (Counts.Loads, Counts.Parses, Counts.ColorMappings));
        }
    }
}
