using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

/// <summary>The question of a discard while a diff option hides changes. Each question is cancelled.</summary>
[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DiscardHiddenChangesWindowTests(HeadlessApp app)
{
    [Theory]
    [InlineData("file", "all whitespace", true)]
    [InlineData("folder", "all whitespace", true)]
    [InlineData("everything", "all whitespace", true)]
    [InlineData("file", "line endings", true)]
    [InlineData("everything", "line endings", true)]
    [InlineData("file", "nothing", false)]
    [InlineData("everything", "nothing", false)]
    public async Task Question_SaysThatHiddenChangesAreDiscardedToo(string target, string ignored, bool expected)
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            driver.ViewModel.Diff.IgnoreWhitespaceChanges = ignored == "all whitespace";
            driver.ViewModel.Diff.IgnoreLineEndingChanges = ignored == "line endings";
            await driver.WaitForAsync(() => tab.ChangesCount == 1);

            // The history view has no selected file, so the toolbar asks about all changes.
            if (target == "everything")
            {
                var discard = driver.Window.GetVisualDescendants().OfType<ToolbarButton>().Single(button => button.Label == "Discard");
                await driver.WaitForAsync(() => discard.IsEffectivelyEnabled);
                WindowDriver.Click(discard);
            }
            else
            {
                await SelectRowAsync(driver, tab, folder: target == "folder");
                driver.Press(PhysicalKey.Delete);
            }

            var question = await driver.WaitForDialogAsync<ConfirmDialog>();

            Assert.Equal(expected, Texts(question).Any(text => text.EndsWith("\n" + DiscardQuestion.HiddenChangesLine, StringComparison.Ordinal)));
            WindowDriver.Press(question, PhysicalKey.Escape);
            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);
        });
    }

    [Fact]
    public async Task Question_WithTheNoticeOfAChangedFile_SaysItToo()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            driver.ViewModel.Diff.IgnoreWhitespaceChanges = true;
            await SelectRowAsync(driver, tab, folder: false);
            await driver.WaitForAsync(() => tab.ChangesDiffLines?.Any(line => line.Text == "TWO") == true);
            // No refresh comes before the key.
            tab.SetRefreshMode(RefreshMode.Paused);
            repo.WriteFile("dir/a.txt", "one  \nimportant work\n");

            driver.Press(PhysicalKey.Delete);
            var question = await driver.WaitForDialogAsync<ConfirmDialog>();

            var texts = Texts(question);
            Assert.Contains(texts, text => text.EndsWith("but not the whitespace changes.", StringComparison.Ordinal));
            Assert.Contains(texts, text => text.EndsWith("\n" + DiscardQuestion.HiddenChangesLine, StringComparison.Ordinal));
            WindowDriver.Press(question, PhysicalKey.Escape);
            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);
        });
    }

    // One change that the diff shows and one that the options hide.
    private static TempRepo CreateRepo() =>
        RepoStart.Create("discard-hidden", repo =>
        {
            repo.Run("config", "core.autocrlf", "false");
            repo.WriteFile("dir/a.txt", "one\ntwo\n");
            repo.Commit("Add a file");
            repo.WriteFile("dir/a.txt", "one  \nTWO\n");
        });

    private static async Task SelectRowAsync(WindowDriver driver, RepoTabViewModel tab, bool folder)
    {
        tab.ShowWorkspace(changes: true);
        var list = driver.Find<ListBox>("UnstagedChangesList");
        Control? Row() => list.GetRealizedContainers()
            .FirstOrDefault(row => folder ? row.DataContext is FileFolderRow : row.DataContext is ChangeFileRow);
        await driver.WaitForAsync(() => Row() is { Bounds.Width: > 0 });
        WindowDriver.Click(Row()!);
    }

    private static IReadOnlyList<string> Texts(ConfirmDialog question) =>
        question.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text ?? string.Empty).ToList();
}
