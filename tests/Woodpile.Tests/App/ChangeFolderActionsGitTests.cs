using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Platform.Shell;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

// The same path as in the app: the status, the rows of a list, the files of a folder row, one git call.
[Trait("Category", "Integration")]
public sealed class ChangeFolderActionsGitTests
{
    [Fact]
    public async Task StageFolder_StagesItsFilesAndNoOther()
    {
        using var repo = MixedRepo();
        var (session, trees) = await OpenAsync(repo);
        var files = FilesOfFolder(trees, isStaged: false, "work dir");

        await new IndexOps(repo.Runner).StageAsync(repo.RepoPath, files.Select(file => file.Path).ToList(), cancellationToken: TestContext.Current.CancellationToken);

        var staged = (await ReadAsync(session)).Where(change => change.IsStaged).Select(change => change.Path).ToList();
        Assert.Equal(["outside.txt"], staged.Where(path => !path.StartsWith("work dir/", StringComparison.Ordinal)));
        Assert.Contains("work dir/new folder/a b.txt", staged);
        Assert.Equal(["outside-new.txt", "outside2.txt"], await UnstagedPathsAsync(session));
        Assert.Equal("ignored", Read(repo, "work dir/skip.log"));
        Assert.DoesNotContain(await ReadAsync(session), change => change.Path.EndsWith(".log", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnstageFolder_UnstagesItsFilesAndNoOther()
    {
        using var repo = MixedRepo();
        repo.Run("add", "-A");
        var (session, trees) = await OpenAsync(repo);
        var before = await ReadAsync(session);
        var files = FilesOfFolder(trees, isStaged: true, "work dir");

        await new IndexOps(repo.Runner).UnstageAsync(repo.RepoPath, DiscardTargets.ForUnstage(files), cancellationToken: TestContext.Current.CancellationToken);

        var staged = (await ReadAsync(session)).Where(change => change.IsStaged).Select(change => change.Path);
        Assert.Equal(
            before.Where(change => change.IsStaged && !change.Path.StartsWith("work dir/", StringComparison.Ordinal))
                .Select(change => change.Path)
                .Order(StringComparer.Ordinal),
            staged.Order(StringComparer.Ordinal));
        Assert.Equal("changed", Read(repo, "work dir/изменён.txt"));
        Assert.Equal("new", Read(repo, "work dir/новый файл.txt"));
    }

    [Fact]
    public async Task UnstageFolderOfRenamedFiles_LeavesTheIndexEqualToHead()
    {
        using var repo = new TempRepo();
        repo.WriteFile("lib/one.cs", "1");
        repo.WriteFile("lib/two.cs", "2");
        repo.Commit("initial");
        repo.Run("mv", "lib", "core");
        var (_, trees) = await OpenAsync(repo);
        var files = FilesOfFolder(trees, isStaged: true, "core");

        await new IndexOps(repo.Runner).UnstageAsync(repo.RepoPath, DiscardTargets.ForUnstage(files), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Empty(repo.Run("diff", "--cached", "--name-only", "HEAD").StandardOutput);
        Assert.Equal("1", Read(repo, "core/one.cs"));
    }

    [Fact]
    public async Task DiscardFolder_TouchesOnlyTheConfirmedPaths()
    {
        using var repo = MixedRepo();
        var (session, trees) = await OpenAsync(repo);
        var files = FilesOfFolder(trees, isStaged: false, "work dir");
        var selection = await DiscardTargets.ForSelectionAsync(files, folder => session.ReadUntrackedFilesAsync(folder));
        // Appears while the dialog is open.
        repo.WriteFile("work dir/later.txt", "later");

        await new DiscardOps(session, new DeletingShell()).DiscardAsync(selection.Tracked, selection.UntrackedFiles, selection.UntrackedFolders, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("original", Read(repo, "work dir/изменён.txt"));
        Assert.Equal("original", Read(repo, "work dir/deleted.txt"));
        Assert.False(System.IO.File.Exists(Full(repo, "work dir/новый файл.txt")));
        Assert.False(Directory.Exists(Full(repo, "work dir/new folder")));
        Assert.Equal("later", Read(repo, "work dir/later.txt"));
        Assert.Equal("ignored", Read(repo, "work dir/skip.log"));
        Assert.Equal("ignored", Read(repo, "work dir/new folder2/skip.log"));
        Assert.False(System.IO.File.Exists(Full(repo, "work dir/new folder2/kept out.txt")));
        Assert.Equal("changed", Read(repo, "outside2.txt"));
        Assert.Equal("new", Read(repo, "outside-new.txt"));
        Assert.Equal("staged", Read(repo, "work dir/staged.txt"));
        Assert.Contains("work dir/staged.txt", (await ReadAsync(session)).Where(change => change.IsStaged).Select(change => change.Path));
        Assert.Equal(["outside-new.txt", "outside2.txt", "work dir/later.txt"], await UnstagedPathsAsync(session));
    }

    [Fact]
    public async Task StageUnstageAndDiscardFolder_With2000Files_UsesOneCallEach()
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.log\n");
        for (var i = 0; i < 2000; i++)
        {
            repo.WriteFile($"big/sub {i % 20}/файл number {i:D4} with a long name.txt", "original");
        }

        repo.WriteFile("other.txt", "original");
        repo.Commit("initial");
        for (var i = 0; i < 2000; i++)
        {
            repo.WriteFile($"big/sub {i % 20}/файл number {i:D4} with a long name.txt", "changed");
        }

        repo.WriteFile("other.txt", "changed");
        var (session, trees) = await OpenAsync(repo);
        var ops = new IndexOps(repo.Runner);
        var paths = FilesOfFolder(trees, false, "big").Select(file => file.Path).ToList();
        Assert.Equal(2000, paths.Count);

        await ops.StageAsync(repo.RepoPath, paths, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(["other.txt"], await UnstagedPathsAsync(session));

        await ops.UnstageAsync(repo.RepoPath, paths, cancellationToken: TestContext.Current.CancellationToken);
        Assert.DoesNotContain(await ReadAsync(session), change => change.IsStaged);

        await new DiscardOps(session, new DeletingShell()).DiscardAsync(paths, [], [], cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(["other.txt"], (await ReadAsync(session)).Select(change => change.Path));
        Assert.Equal("changed", Read(repo, "other.txt"));
    }

    private static TempRepo MixedRepo() =>
        SharedStart.Create(nameof(ChangeFolderActionsGitTests), repo =>
        {
            repo.WriteFile(".gitignore", "*.log\n");
            repo.WriteFile("work dir/изменён.txt", "original");
            repo.WriteFile("work dir/deleted.txt", "original");
            repo.WriteFile("work dir/old name.txt", "a line that makes git see a rename\nsecond line\n");
            repo.WriteFile("work dir/staged.txt", "original");
            repo.WriteFile("outside.txt", "original");
            repo.WriteFile("outside2.txt", "original");
            repo.Commit("initial");
            repo.WriteFile("work dir/staged.txt", "staged");
            repo.WriteFile("outside.txt", "changed");
            repo.Run("mv", "work dir/old name.txt", "work dir/новое имя.txt");
            repo.Run("add", "--", "work dir/staged.txt", "outside.txt");
            repo.WriteFile("work dir/изменён.txt", "changed");
            System.IO.File.Delete(Full(repo, "work dir/deleted.txt"));
            repo.WriteFile("work dir/новый файл.txt", "new");
            repo.WriteFile("work dir/new folder/a b.txt", "new");
            repo.WriteFile("work dir/new folder2/kept out.txt", "new");
            repo.WriteFile("work dir/new folder2/skip.log", "ignored");
            repo.WriteFile("work dir/skip.log", "ignored");
            repo.WriteFile("outside2.txt", "changed");
            repo.WriteFile("outside-new.txt", "new");
        });

    private static async Task<(RepoSession Session, ChangeTrees Trees)> OpenAsync(TempRepo repo)
    {
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var items = (await ReadAsync(session))
            .Select(change => new FileChangeItem(change.Path, change.OldPath, change.Status, change.IsStaged))
            .ToList();
        var trees = new ChangeTrees();
        trees.Update(items.Where(item => item.IsStaged).ToList(), items.Where(item => !item.IsStaged).ToList(), true, null);
        return (session, trees);
    }

    private static IReadOnlyList<FileChangeItem> FilesOfFolder(ChangeTrees trees, bool isStaged, string key)
    {
        var folder = trees.Tree(isStaged).Rows.Cast<ITreeRow>().OfType<FileFolderRow>().Single(row => row.FolderKey == key);
        trees.Select(isStaged, [folder]);
        Assert.Equal(folder.FileCount, trees.SelectedFiles.Count);
        return trees.SelectedFiles;
    }

    private static async Task<IReadOnlyList<FileChange>> ReadAsync(RepoSession session) =>
        (await session.ReadStatusAsync()).Changes;

    private static async Task<IEnumerable<string>> UnstagedPathsAsync(RepoSession session) =>
        (await ReadAsync(session)).Where(change => !change.IsStaged).Select(change => change.Path).Order(StringComparer.Ordinal).ToList();

    private static string Full(TempRepo repo, string path) => Path.Combine(repo.RepoPath, path);

    private static string Read(TempRepo repo, string path) => System.IO.File.ReadAllText(Full(repo, path));

    private sealed class DeletingShell : IPlatformShell
    {
        public void OpenFolder(string path) { }

        public void OpenFile(string path) { }

        public void OpenUrl(string url) { }

        public void OpenInEditor(string? command, string path) { }

        public void OpenTerminal(string path, string? command = null) { }

        public void DeleteToRecycleBin(string path) => System.IO.File.Delete(path);

        public void AllowSetForegroundWindow(int processId) { }
    }
}
