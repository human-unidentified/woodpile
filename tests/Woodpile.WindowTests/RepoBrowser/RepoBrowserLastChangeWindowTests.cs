using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.App.Highlighting;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RepoBrowserLastChangeWindowTests(HeadlessApp app)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ColumnFollowsCapabilityAtMinimumSize(bool supported)
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a");
        repo.Commit("Initial");
        await app.RunAsync(async driver =>
        {
            var (window, model) = await OpenAsync(repo, supported, false);
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            await driver.WaitForAsync(() => model.HasContentsEntries && (!supported ||
                model.ContentsEntries[0].LastChange.StartsWith("Long", StringComparison.Ordinal)));
            window.UpdateLayout();
            var body = window.FindControl<Grid>("BodyGrid")!;
            var before = body.ColumnDefinitions[0].ActualWidth;
            var splitter = body.GetVisualDescendants().OfType<GridSplitter>().Single();
            var start = splitter.TranslatePoint(new Point(splitter.Bounds.Width / 2, splitter.Bounds.Height / 2), window)!.Value;
            var end = new Point(window.Bounds.Width - 10, start.Y);
            window.MouseMove(start);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left);
            window.UpdateLayout();
            Assert.True(body.ColumnDefinitions[0].ActualWidth > before + 50);
            Assert.InRange(body.ColumnDefinitions[2].ActualWidth, 260, 261);
            var view = window.FindControl<RepoContentsView>("ContentsView")!;
            var header = view.FindControl<TextBlock>("LastChangeHeader")!;
            Assert.Equal(supported, header.IsEffectivelyVisible);
            var name = view.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "a.txt");
            var nameOrigin = name.TranslatePoint(new Point(0, 0), view)!.Value;
            Assert.True(name.Bounds.Width >= 50);
            Assert.True(nameOrigin.X >= 0);
            if (supported)
            {
                var cell = view.GetVisualDescendants().OfType<TextBlock>()
                    .Single(text => text.Text?.Contains("Long ", StringComparison.Ordinal) == true);
                var cellOrigin = cell.TranslatePoint(new Point(0, 0), view)!.Value;
                var cellWindowOrigin = cell.TranslatePoint(new Point(0, 0), window)!.Value;
                var headerOrigin = header.TranslatePoint(new Point(0, 0), view)!.Value;
                Assert.True(cellOrigin.X >= nameOrigin.X + name.Bounds.Width);
                Assert.True(cellOrigin.X + cell.Bounds.Width <= view.Bounds.Width);
                Assert.True(cellWindowOrigin.X + cell.Bounds.Width <= window.Bounds.Width);
                Assert.InRange(Math.Abs(headerOrigin.X - cellOrigin.X), 0, 2);
                Assert.NotNull(ToolTip.GetTip(cell));
            }
            window.Close();
            await driver.ConfirmCloseAsync(window);
        });
    }

    [Fact]
    public async Task FailedMetadataKeepsNamesAndShowsNotice()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a");
        repo.Commit("Initial");
        await app.RunAsync(async driver =>
        {
            var (window, model) = await OpenAsync(repo, true, true);
            await driver.WaitForAsync(() => model.HasContentsNotice);
            Assert.Equal("a.txt", Assert.Single(model.ContentsEntries).Name);
            Assert.Contains("unavailable", model.ContentsNotice);
            Assert.True(model.ShowLastChangeColumn);
            window.Close();
            await driver.ConfirmCloseAsync(window);
        });
    }

    private static async Task<(RepoBrowserWindow, RepoBrowserViewModel)> OpenAsync(TempRepo repo, bool supported, bool fail)
    {
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var ui = new AvaloniaUiDispatcher();
        var syntax = new SyntaxService(ui, HighlightFixture.CreateLoader(_ => { }), _ => { });
        var dependencies = new RepoBrowserDependencies(ui, syntax, new DiffDisplayViewModel(), SupportsLastModified: supported);
        var model = new RepoBrowserViewModel(session, new RepoTreeCache(), new Host(), "test", "main", dependencies: dependencies);
        model.LastChangeSource = (_, _, _) => fail
            ? Task.FromException<IReadOnlyDictionary<string, LastChange>>(new IOException("unavailable"))
            : Task.FromResult<IReadOnlyDictionary<string, LastChange>>(new Dictionary<string, LastChange>
            {
                ["a.txt"] = new("id", DateOnly.FromDateTime(DateTime.UtcNow), "Long " + new string('x', 500)),
            });
        var window = new RepoBrowserWindow(model, BrowserWindowState.Default, 0, _ => { });
        window.Show();
        await model.InitializeAsync();
        return (window, model);
    }

    private sealed class Host : IRepoBrowserHost
    {
        public event Action? RefsChanged { add { } remove { } }
        public event Action? Closed { add { } remove { } }
    }
}
