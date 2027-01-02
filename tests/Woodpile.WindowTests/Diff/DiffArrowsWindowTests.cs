using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

/// <summary>The arrows of the diff header and their keys.</summary>
[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DiffArrowsWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task ArrowsAndKeys_GoAcrossTheFiles_AndStopAtBothEnds()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", Text(changed: false));
        repo.WriteFile("b.txt", Text(changed: false));
        repo.Commit("Add files");
        repo.WriteFile("a.txt", Text(changed: true));
        repo.WriteFile("b.txt", Text(changed: true));
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            tab.ShowWorkspace(changes: true);
            await driver.WaitForAsync(() => tab.UnstagedChanges.Count == 2);
            var view = driver.Find<DiffViewControl>("ChangesDiffView");
            var buttons = driver.Find<DiffToolbar>("ChangesDiffToolbar").Children.OfType<Button>().ToList();
            var previous = buttons.Single(button => button.Name == "PreviousChangeButton");
            var next = buttons.Single(button => button.Name == "NextChangeButton");
            Assert.False(previous.IsEffectivelyEnabled);
            Assert.False(next.IsEffectivelyEnabled);

            tab.SetSelectedChanges([.. tab.UnstagedChanges], tab.UnstagedChanges[0]);
            await driver.WaitForAsync(() => tab.ChangesDiffLines is not null && view.HasDrawnItsLines && next.IsEffectivelyEnabled);
            var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
            await driver.WaitForAsync(() => scroll.Extent.Height > scroll.Viewport.Height);
            Assert.False(previous.IsEffectivelyEnabled);

            // The marks of the scroll bar: removed lines on the left, added on the right, one for each group.
            await driver.WaitForAsync(() => view.DrawnChangeMarks.Count > 0);
            var removed = view.DrawnChangeMarks.Where(mark => mark.Kind == DiffLineKind.Removed).ToList();
            var added = view.DrawnChangeMarks.Where(mark => mark.Kind == DiffLineKind.Added).ToList();
            Assert.Equal(16, removed.Count);
            Assert.Equal(16, added.Count);
            Assert.True(removed[0].Place.X < added[0].Place.X);
            Assert.All(view.DrawnChangeMarks, mark => Assert.InRange(mark.Place.Bottom, 0, scroll.Bounds.Height + 2));

            // Eight groups in each of the two files.
            var offsets = new List<double>();
            for (var group = 0; group < 16; group++)
            {
                Assert.True(next.IsEffectivelyEnabled);
                driver.Press(PhysicalKey.F7);
                offsets.Add(scroll.Offset.Y);
            }

            Assert.Equal(offsets.Order(), offsets);
            Assert.True(offsets[^1] > offsets[7]);
            Assert.False(next.IsEffectivelyEnabled);
            Assert.True(previous.IsEffectivelyEnabled);
            driver.Press(PhysicalKey.F7);
            Assert.Equal(offsets[^1], scroll.Offset.Y);

            for (var group = 14; group >= 0; group--)
            {
                driver.Press(PhysicalKey.F7, RawInputModifiers.Shift);
                Assert.Equal(offsets[group], scroll.Offset.Y);
            }

            Assert.False(previous.IsEffectivelyEnabled);
            WindowDriver.Click(next);
            Assert.Equal(offsets[1], scroll.Offset.Y);
        });
    }

    [Fact]
    public async Task Keys_MoveTheCommitDiff_SideBySide()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", Text(changed: false));
        repo.Commit("Add a file");
        repo.WriteFile("a.txt", Text(changed: true));
        repo.Commit("Change");
        await app.RunAsync(async driver =>
        {
            driver.ViewModel.Diff.Mode = DiffViewMode.SideBySide;
            var tab = await driver.OpenAsync(repo, commits: 2);
            await tab.SelectCommitByShaAsync(repo.Run("rev-parse", "HEAD").StandardOutput.Trim());
            var pane = driver.Find<DiffPane>("DiffGrid");
            var view = pane.FindControl<DiffViewControl>("DiffView")!;
            var next = pane.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "NextChangeButton");
            await driver.WaitForAsync(() => view.HasDrawnItsLines && next.IsEffectivelyEnabled);
            var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
            await driver.WaitForAsync(() => scroll.Extent.Height > scroll.Viewport.Height);

            driver.Press(PhysicalKey.F7);
            var first = scroll.Offset.Y;
            driver.Press(PhysicalKey.F7);
            driver.Press(PhysicalKey.F7);

            Assert.True(scroll.Offset.Y > first);
        });
    }

    private static string Text(bool changed) =>
        string.Concat(Enumerable.Range(1, 200).Select(line => changed && line % 25 == 0 ? "changed\n" : $"line {line}\n"));
}
