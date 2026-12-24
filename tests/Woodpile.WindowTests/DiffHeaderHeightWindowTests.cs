using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Woodpile.App.Controls;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

/// <summary>Buttons for selected lines appear after a click. The lines under the pointer must not move then.</summary>
[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DiffHeaderHeightWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task ClicksAndDragsInTheDiff_KeepTheLinesInTheirPlace()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", Text("old"));
        repo.Commit("Add a file");
        repo.WriteFile("a.txt", Text("new"));
        await app.RunAsync(async driver =>
        {
            var window = driver.Window;
            var tab = await driver.OpenAsync(repo, commits: 1);
            tab.ShowWorkspace(changes: true);
            await driver.WaitForAsync(() => tab.UnstagedChanges.Count == 1);
            driver.Find<ListBox>("UnstagedChangesList").SelectedIndex = 0;
            var view = driver.Find<DiffViewControl>("ChangesDiffView");
            await driver.WaitForAsync(() => tab.ChangesDiffLines is not null && view.HasDrawnItsLines);
            var header = driver.Find<Border>("ChangesDiffHeader");
            var actions = driver.Find<WrapPanel>("ChangesDiffActions");
            var columns = driver.Find<Grid>("ChangesGrid").ColumnDefinitions;
            var rows = new HashSet<int>();

            // From the narrowest diff pane to a wide one.
            (double Window, double Lists)[] sizes =
                [(window.MinWidth, 340), (window.MinWidth, 280), (1280, 680), (1280, 520), (1280, 380), (1920, 380)];
            foreach (var (width, lists) in sizes)
            {
                window.Width = width;
                columns[0].Width = new GridLength(lists);
                await driver.WaitForAsync(() => window.ClientSize.Width == width);
                Layout();
                rows.Add(Grid.GetRow(actions));
                var point = view.TranslatePoint(new Point(120, 60), window)!.Value;
                Assert.True(point.X + 100 < width, $"The diff pane is outside the window: {point.X}");
                var before = (header.Bounds.Height, view.TranslatePoint(default, window));
                void AssertNothingMoved()
                {
                    Layout();
                    Assert.Equal(before, (header.Bounds.Height, view.TranslatePoint(default, window)));
                }

                window.MouseMove(point);
                window.MouseDown(point, MouseButton.Left);
                await driver.WaitForAsync(() => tab.HasSelectedLines);
                await driver.WaitForAsync(() => tab.HasSelectedLines, () => $"{width} {lists} {point} {window.InputHitTest(point)} view {view.Bounds} row {Grid.GetRow(actions)} lines {tab.ChangesDiffLines?.Count} sel {string.Join(',', view.SelectedLineIndexes)} {tab.SelectedWorkingDiffLinesCount}");
                AssertNothingMoved();
                var clicked = view.SelectedLineIndexes.Single();

                window.MouseMove(point + new Point(0, 60), RawInputModifiers.LeftMouseButton);
                await driver.WaitForAsync(() => tab.SelectedWorkingDiffLinesCount > 1);
                AssertNothingMoved();
                window.MouseUp(point + new Point(0, 60), MouseButton.Left);
                AssertNothingMoved();

                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                AssertNothingMoved();
                Assert.Equal(clicked, view.SelectedLineIndexes.Single());

                // The header line of the hunk is no line to act on. The buttons for lines go away again.
                var hunkHeader = view.TranslatePoint(new Point(10, 8), window)!.Value;
                window.MouseDown(hunkHeader, MouseButton.Left);
                window.MouseUp(hunkHeader, MouseButton.Left);
                await driver.WaitForAsync(() => !tab.HasSelectedLines);
                AssertNothingMoved();
            }

            // One row of buttons where they fit, two where they do not.
            Assert.Equal([0, 1], rows.Order());

            void Layout()
            {
                // The header is fitted after a layout pass, and then needs one more.
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                window.UpdateLayout();
                // A click hits what was drawn last.
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
        });
    }

    private static string Text(string word) =>
        string.Concat(Enumerable.Range(1, 12).Select(line => $"{word} line {line}\n"));
}
