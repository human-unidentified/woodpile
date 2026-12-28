using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DeleteWorktreeWindowTests(HeadlessApp app)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DetachedHeadWithOwnCommits_SaysWhereTheCommitsAre(bool confirm)
    {
        using var repo = HistoryRepo.Create(1);
        var path = AddWorktree(repo, "--detach");
        repo.Run("-C", path, "commit", "--quiet", "--allow-empty", "-m", "Only here");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var messages = new List<string>();
            driver.ViewModel.PropertyChanged += (_, _) => messages.Add(driver.ViewModel.StatusMessage);
            var dialog = await OpenDialogAsync(driver, tab);
            Assert.Contains(
                "This worktree is on a detached HEAD, and no branch or tag has its last commits. Woodpile keeps them in Actions > Backups as detached-linked.",
                VisibleTextsOf(dialog));

            await AnswerAsync(driver, dialog, confirm);

            var backups = repo.Run("for-each-ref", "--format=%(subject)", "refs/woodpile/backup/branch/").StandardOutput.Trim();
            Assert.Equal(confirm ? "Only here" : string.Empty, backups);
            Assert.Equal(!confirm, Directory.Exists(path));
            Assert.Equal(confirm, messages.Contains("Worktree linked deleted. Its commits are in Actions > Backups as detached-linked."));
        });
    }

    [Fact]
    public async Task FolderThatIsAlreadyGone_DeletesTheEntryAndKeepsTheCommits()
    {
        using var repo = HistoryRepo.Create(1);
        var path = AddWorktree(repo, "--detach");
        repo.Run("-C", path, "commit", "--quiet", "--allow-empty", "-m", "Only here");
        File.WriteAllText(Path.Combine(path, "new.txt"), "new");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var dialog = await OpenDialogAsync(driver, tab, () => TestDirectory.Delete(path));
            Assert.Contains("The folder of this worktree is already gone. Only its entry in git is deleted.", VisibleTextsOf(dialog));

            await AnswerAsync(driver, dialog, confirm: true);

            Assert.DoesNotContain("linked", repo.Run("worktree", "list").StandardOutput);
            Assert.Equal("Only here", repo.Run("for-each-ref", "--format=%(subject)", "refs/woodpile/backup/branch/").StandardOutput.Trim());
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CleanWorktreeWithASubmodule_NamesItAndNeedsTheForceBox(bool confirm)
    {
        using var child = HistoryRepo.Create(1);
        using var repo = CreateRepoWithSubmodule(child);
        var path = AddWorktree(repo, "-b", "linked");
        repo.Run("-C", path, "submodule", "--quiet", "update", "--init");
        CommitInSubmodule(repo, path);
        repo.Run("-C", path, "commit", "--quiet", "-am", "Move the submodule");
        File.WriteAllText(Path.Combine(repo.RepoPath, ".git", "info", "exclude"), ".env\n");
        File.WriteAllText(Path.Combine(path, ".env"), "secret");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var dialog = await OpenDialogAsync(driver, tab);

            var texts = VisibleTextsOf(dialog);
            Assert.DoesNotContain("This worktree has no local changes.", texts);
            Assert.Contains(
                "These submodules are deleted too, with their git folders and all files in them. Their commits, branches and stashes that are only in this worktree will be lost.",
                texts);
            Assert.Contains("libs/child", texts);
            Assert.Contains("1 commit on no remote branch", texts);
            var focused = dialog.FocusManager!.GetFocusedElement() as Button;
            Assert.Same(ButtonOf(dialog, "Cancel"), focused);
            Assert.Contains(":focus-visible", focused!.Classes);
            Assert.Contains("Ignored files are deleted too, for example .env.", texts);
            Assert.True(ButtonOf(dialog, "Cancel").IsDefault);
            Assert.False(ButtonOf(dialog, "Delete").IsEnabled);
            if (confirm)
            {
                Assert.Contains("Delete anyway (discard 1 submodule)", texts);
                CheckForceBox(dialog);
            }

            await AnswerAsync(driver, dialog, confirm);

            Assert.Equal(!confirm, File.Exists(Path.Combine(path, ".env")));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangedSubmodule_IsNotAlsoCountedAsAChangedFile(bool withNewFile)
    {
        using var child = HistoryRepo.Create(1);
        using var repo = CreateRepoWithSubmodule(child);
        var path = AddWorktree(repo, "-b", "linked");
        repo.Run("-C", path, "submodule", "--quiet", "update", "--init");
        CommitInSubmodule(repo, path);
        if (withNewFile)
        {
            File.WriteAllText(Path.Combine(path, "new.txt"), "new");
        }

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var dialog = await OpenDialogAsync(driver, tab);

            var texts = VisibleTextsOf(dialog);
            Assert.Equal(withNewFile, texts.Contains("This worktree has 1 changed file."));
            Assert.Contains(withNewFile ? "Delete anyway (discard 1 changed file and 1 submodule)" : "Delete anyway (discard 1 submodule)", texts);
            Assert.False(ButtonOf(dialog, "Delete").IsEnabled);
            CheckForceBox(dialog);

            await AnswerAsync(driver, dialog, confirm: true);

            Assert.False(Directory.Exists(path));
        });
    }

    [Fact]
    public async Task NewFileDuringAQuestionAboutADirtySubmodule_StopsTheDelete()
    {
        using var child = HistoryRepo.Create(1);
        using var repo = CreateRepoWithSubmodule(child);
        var path = AddWorktree(repo, "-b", "linked");
        repo.Run("-C", path, "submodule", "--quiet", "update", "--init");
        File.WriteAllText(Path.Combine(path, "libs", "child", "precious.txt"), "in the submodule");
        var file = Path.Combine(path, "precious.txt");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var dialog = await OpenDialogAsync(driver, tab);
            Assert.Contains("Delete anyway (discard 1 submodule)", VisibleTextsOf(dialog));
            CheckForceBox(dialog);
            File.WriteAllText(file, "late");

            WindowDriver.ClickAtOnce(ButtonOf(dialog, "Delete"));

            await driver.WaitForAsync(() => driver.Tab.Progress.Title.StartsWith("Remove worktree", StringComparison.Ordinal) && !driver.Tab.Progress.IsRunning);
            Assert.True(File.Exists(file));
            Assert.Equal("Remove worktree failed", driver.Tab.Progress.Title);
        });
    }

    [Fact]
    public async Task CommitInASubmoduleDuringTheQuestion_StopsTheDelete()
    {
        using var child = HistoryRepo.Create(1);
        using var repo = CreateRepoWithSubmodule(child);
        var path = AddWorktree(repo, "-b", "linked");
        repo.Run("-C", path, "submodule", "--quiet", "update", "--init");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var dialog = await OpenDialogAsync(driver, tab);
            CheckForceBox(dialog);
            CommitInSubmodule(repo, path);

            WindowDriver.ClickAtOnce(ButtonOf(dialog, "Delete"));

            await driver.WaitForAsync(() => driver.Tab.Progress.Title.StartsWith("Remove worktree", StringComparison.Ordinal) && !driver.Tab.Progress.IsRunning);
            Assert.Equal("Remove worktree failed", driver.Tab.Progress.Title);
            Assert.True(File.Exists(Path.Combine(path, "libs", "child", ".git")));
        });
    }

    [Fact]
    public async Task SubmoduleInitThatFailed_CanStillBeDeletedWithTheForceBox()
    {
        using var child = HistoryRepo.Create(1);
        using var repo = CreateRepoWithSubmodule(child);
        var path = AddWorktree(repo, "-b", "linked");
        repo.Run("config", "submodule.libs/child.url", Path.Combine(repo.RepoPath, "missing"));
        Assert.Throws<GitException>(() => repo.Run("-C", path, "submodule", "--quiet", "update", "--init"));
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var dialog = await OpenDialogAsync(driver, tab);

            var texts = VisibleTextsOf(dialog);
            Assert.Contains("This worktree has no local changes.", texts);
            Assert.Contains(
                "git deletes this worktree only with --force, because it finds traces of a submodule here. Woodpile found no submodule repository that would be lost.",
                texts);
            Assert.Contains("Delete anyway (--force)", texts);
            Assert.False(ButtonOf(dialog, "Delete").IsEnabled);
            CheckForceBox(dialog);

            await AnswerAsync(driver, dialog, confirm: true);

            Assert.False(Directory.Exists(path));
        });
    }

    [Fact]
    public async Task FolderThatIsAlreadyGone_StillNamesTheSubmodule()
    {
        using var child = HistoryRepo.Create(1);
        using var repo = CreateRepoWithSubmodule(child);
        var path = AddWorktree(repo, "-b", "linked");
        repo.Run("-C", path, "submodule", "--quiet", "update", "--init");
        CommitInSubmodule(repo, path);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var dialog = await OpenDialogAsync(driver, tab, () => TestDirectory.Delete(path));

            var texts = VisibleTextsOf(dialog);
            Assert.Contains("The folder of this worktree is already gone.", texts);
            Assert.Contains(
                "The git folders of these submodules still exist and are deleted too. Their commits, branches and stashes that are only in this worktree will be lost.",
                texts);
            Assert.Contains("libs/child", texts);
            Assert.Contains("1 commit on no remote branch", texts);
            Assert.False(ButtonOf(dialog, "Delete").IsEnabled);
            CheckForceBox(dialog);

            await AnswerAsync(driver, dialog, confirm: true);

            Assert.False(Directory.Exists(Path.Combine(repo.RepoPath, ".git", "worktrees", "linked")));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NewFileThatTheConfigHides_IsNotDeletedWithoutAQuestion(bool duringTheQuestion)
    {
        using var repo = HistoryRepo.Create(1);
        repo.Run("config", "status.showUntrackedFiles", "no");
        var path = AddWorktree(repo, "-b", "linked");
        var file = Path.Combine(path, "new.txt");
        if (!duringTheQuestion)
        {
            File.WriteAllText(file, "new");
        }

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var dialog = await OpenDialogAsync(driver, tab);
            if (!duringTheQuestion)
            {
                Assert.Contains("This worktree has 1 changed file.", VisibleTextsOf(dialog));
                Assert.Contains("Delete anyway (discard 1 changed file)", VisibleTextsOf(dialog));
                Assert.False(ButtonOf(dialog, "Delete").IsEnabled);
                await AnswerAsync(driver, dialog, confirm: false);
                return;
            }

            File.WriteAllText(file, "new");
            WindowDriver.ClickAtOnce(ButtonOf(dialog, "Delete"));
            await driver.WaitForAsync(() => driver.Tab.Progress.Title.StartsWith("Remove worktree", StringComparison.Ordinal) && !driver.Tab.Progress.IsRunning);
            Assert.Equal("Remove worktree failed", driver.Tab.Progress.Title);
            Assert.True(File.Exists(file));
        });
    }

    private static TempRepo CreateRepoWithSubmodule(TempRepo child)
    {
        var repo = HistoryRepo.Create(1);
        repo.Run("submodule", "--quiet", "add", child.RepoPath, "libs/child");
        repo.Commit("Add the submodule");
        return repo;
    }

    private static void CommitInSubmodule(TempRepo repo, string path) =>
        repo.Run(
            "-C", Path.Combine(path, "libs", "child"), "-c", "user.name=Test", "-c", "user.email=test@example.com",
            "commit", "--quiet", "--allow-empty", "-m", "Only here");

    // Inside ".git", so the folder goes away with the repository.
    private static string AddWorktree(TempRepo repo, params string[] options)
    {
        var path = Path.Combine(repo.RepoPath, ".git", "linked");
        repo.Run(["worktree", "add", "--quiet", .. options, path]);
        return path;
    }

    private static async Task<DeleteWorktreeDialog> OpenDialogAsync(WindowDriver driver, RepoTabViewModel tab, Action? beforeClick = null)
    {
        driver.ViewModel.SidebarWorktreesExpanded = true;
        await driver.WaitForAsync(() => WorktreeButton(driver, tab) is { Bounds.Width: > 0 });
        var button = WorktreeButton(driver, tab)!;
        button.BringIntoView();
        await driver.WaitForAsync(() => button.IsEffectivelyVisible);
        button.RaiseEvent(new ContextRequestedEventArgs());
        await driver.WaitForAsync(() => FindDeleteItem(driver) is not null);
        var delete = FindDeleteItem(driver)!;
        beforeClick?.Invoke();
        delete.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        return await driver.WaitForDialogAsync<DeleteWorktreeDialog>();
    }

    /// <summary>Enter is the answer of a user who does not read: it must cancel.</summary>
    private static async Task AnswerAsync(WindowDriver driver, DeleteWorktreeDialog dialog, bool confirm)
    {
        if (confirm)
        {
            WindowDriver.ClickAtOnce(ButtonOf(dialog, "Delete"));
            await driver.WaitForAsync(() => driver.Tab.Progress.Title == "Remove worktree" && !driver.Tab.Progress.IsRunning);
        }
        else
        {
            WindowDriver.Press(dialog, PhysicalKey.Enter);
        }

        await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);
        await driver.WaitForIdleAsync();
    }

    private static Button? WorktreeButton(WindowDriver driver, RepoTabViewModel tab) =>
        tab.WorktreeList.Worktrees.Count == 1
            ? driver.Window.GetVisualDescendants().OfType<Button>().SingleOrDefault(button => ReferenceEquals(button.DataContext, tab.WorktreeList.Worktrees[0]) && button.Classes.Contains("it"))
            : null;

    private static MenuItem? FindDeleteItem(WindowDriver driver) =>
        driver.Window.GetVisualDescendants().OfType<MenuItem>().SingleOrDefault(item => Equals(item.Header, "Delete worktree..."));

    private static void CheckForceBox(Window dialog) =>
        dialog.GetVisualDescendants().OfType<CheckBox>().First(box => box.IsEffectivelyVisible).IsChecked = true;

    private static Button ButtonOf(Window dialog, string text) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, text));

    private static IReadOnlyList<string> VisibleTextsOf(Window dialog) =>
        dialog.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible).Select(block => block.Text ?? string.Empty).ToList();
}
