using Avalonia.Controls;
using Avalonia.Input;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class BlameFilesWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task CommitDetails_ButtonOpensTheFiles_KeysChangeTheFile_EscSelectsTheLastOne()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.WriteFile("b.bin", "one\0\n");
        repo.WriteFile("c.txt", "one\n");
        repo.Commit("First");
        repo.WriteFile("a.txt", "two\n");
        repo.WriteFile("b.bin", "two\0\n");
        repo.WriteFile("c.txt", "two\n");
        repo.Commit("Second");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var button = driver.Find<DiffPane>("DiffGrid").FindControl<Button>("BlameButton")!;
            await driver.WaitForAsync(() => button.IsEffectivelyEnabled && button.Bounds.Width > 0);

            WindowDriver.Click(button);

            var page = driver.Find<BlameView>("BlameHost");
            var list = page.FindControl<ListBox>("FileListBox")!;
            await driver.WaitForAsync(() => tab.IsBlameView && tab.Blame.IsReady && list.IsEffectivelyVisible);
            Assert.Equal("a.txt", tab.Blame.Path);
            await FocusSelectedAsync(driver, list);

            driver.Press(PhysicalKey.ArrowDown);
            await driver.WaitForAsync(() => tab.Blame.State == BlameState.Binary);
            Assert.True(list.IsKeyboardFocusWithin);

            driver.Press(PhysicalKey.ArrowUp);
            driver.Press(PhysicalKey.ArrowDown);
            driver.Press(PhysicalKey.ArrowDown);
            await driver.WaitForAsync(() => tab.Blame.IsReady && tab.Blame.Path == "c.txt");
            Assert.Equal("3/3", tab.Blame.FileList.Position);
            Assert.True(list.IsKeyboardFocusWithin);

            driver.Press(PhysicalKey.F, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => page.FindControl<TextBox>("FindBox")!.IsFocused);
            driver.Press(PhysicalKey.Escape);
            Assert.True(tab.IsBlameView);
            driver.Press(PhysicalKey.Escape);

            Assert.False(tab.IsBlameView);
            await driver.WaitForAsync(() => tab.CommitDetails.SelectedCommitFile?.Path == "c.txt");
            await driver.WaitForAsync(() => driver.Find<ListBox>("CommitFilesList").SelectedItem is CommitFileRow { File.Path: "c.txt" });
        });
    }

    [Fact]
    public async Task Changes_ShowsDeletedRenamedAndNewFiles_AndSurvivesARefresh()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.WriteFile("b.txt", "bee\n");
        repo.Commit("First");
        repo.Run("mv", "b.txt", "d.txt");
        File.Delete(Path.Combine(repo.RepoPath, "a.txt"));
        repo.WriteFile("c.txt", "new\n");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            tab.ShowWorkspace(changes: true);
            await driver.WaitForAsync(() => tab.UnstagedChanges.Count == 2 && tab.StagedChanges.Count == 1);
            var deleted = tab.UnstagedChanges.Single(change => change.Path == "a.txt");
            var list = driver.Find<ListBox>("UnstagedChangesList");
            await driver.WaitForAsync(() => list.ContainerFromIndex(0) is not null);
            list.SelectedIndex = 0;
            await driver.WaitForAsync(() => tab.ToolChange == deleted && tab.CanBlameSelectedChange);

            driver.Press(PhysicalKey.A, WindowDriver.PlatformModifier | RawInputModifiers.Shift);

            await driver.WaitForAsync(() => tab.IsBlameView && tab.Blame.IsReady);
            Assert.Equal(["one"], tab.Blame.Lines);
            Assert.Equal(["a.txt", "c.txt", "d.txt"], tab.Blame.FileList.Items.Select(file => file.Path));
            var next = driver.Find<BlameView>("BlameHost").FindControl<Button>("NextFileButton")!;
            await driver.WaitForAsync(() => next.IsEffectivelyEnabled && next.Bounds.Width > 0);

            WindowDriver.Click(next);
            await driver.WaitForAsync(() => tab.Blame.State == BlameState.Unavailable);
            Assert.Equal("The file is not tracked yet.", tab.Blame.StateMessage);

            repo.WriteFile("e.txt", "later\n");
            await tab.RefreshStatusAsync();
            await driver.WaitForAsync(() => tab.Blame.FileList.Items.Count == 4);
            Assert.True(tab.IsBlameView);
            Assert.Equal("c.txt", tab.Blame.FileList.Selected?.Path);

            WindowDriver.Click(next);
            await driver.WaitForAsync(() => tab.Blame.IsReady && tab.Blame.Path == "d.txt");
            Assert.Equal(["bee"], tab.Blame.Lines);

            WindowDriver.Click(driver.Find<BlameView>("BlameHost").FindControl<Button>("CloseButton")!);

            Assert.False(tab.IsBlameView);
            await driver.WaitForAsync(() => tab.IsStagedSelected && tab.ToolChange?.Path == "d.txt");
        });
    }

    [Fact]
    public async Task NarrowPage_HidesTheList_AndFileHistoryHasNone()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var page = driver.Find<BlameView>("BlameHost");
            var list = page.FindControl<ListBox>("FileListBox")!;
            await driver.WaitForAsync(() => tab.CommitDetails.SelectedCommitFile is not null);
            await tab.OpenBlameForFileAsync("a.txt");
            await driver.WaitForAsync(() => list.IsEffectivelyVisible);

            driver.Window.MinWidth = 0;
            driver.Window.Width = 600;
            await driver.WaitForAsync(() => !list.IsVisible, () => $"page {page.Bounds.Width}");
            driver.Window.Width = 1200;
            await driver.WaitForAsync(() => list.IsVisible, () => $"page {page.Bounds.Width}");

            tab.LeaveBlame();
            await tab.OpenBlameAsync(new Git.Blame.BlameTarget("a.txt"));
            await driver.WaitForAsync(() => tab.Blame.IsReady);
            Assert.False(list.IsVisible);
            Assert.False(tab.Blame.FileList.HasItems);
        });
    }

    private static async Task FocusSelectedAsync(WindowDriver driver, ListBox list)
    {
        await driver.WaitForAsync(() => list.ContainerFromIndex(list.SelectedIndex) is not null);
        list.ContainerFromIndex(list.SelectedIndex)!.Focus();
        await driver.WaitForAsync(() => list.IsKeyboardFocusWithin);
    }
}
