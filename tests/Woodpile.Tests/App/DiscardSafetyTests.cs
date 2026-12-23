using System.Diagnostics;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Platform.Shell;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

// A discard must never destroy what git does not have. Each test goes the way of the app: status, selection,
// the confirmed paths, the discard.
[Trait("Category", "Integration")]
public sealed class DiscardSafetyTests
{
    [Theory]
    [InlineData("d/a/b.txt")]
    [InlineData("d/a/")]
    public async Task Discard_NewFileWhereAFolderWas_NotSelected_RefusesAndChangesNothing(string selected)
    {
        using var repo = NewRepo("d/a/b.txt", "d/z");
        Directory.Delete(Full(repo, "d/a"), recursive: true);
        repo.WriteFile("d/a", "new work");
        repo.WriteFile("d/z", "changed");
        var shell = new Bin();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DiscardAsync(repo, shell, path => path.StartsWith(selected, StringComparison.Ordinal) || path == "d/z"));

        Assert.Contains("'d/a'", error.Message);
        Assert.Equal("new work", Read(repo, "d/a"));
        Assert.Equal("changed", Read(repo, "d/z"));
        Assert.Empty(shell.Deleted);
    }

    [Fact]
    public async Task Discard_NewFileWhereAFolderWas_Selected_MovesTheFileToTheBinBeforeTheRestore()
    {
        using var repo = NewRepo("d/a/b.txt", "d/z");
        Directory.Delete(Full(repo, "d/a"), recursive: true);
        repo.WriteFile("d/a", "new work");
        var shell = new Bin();

        await DiscardAsync(repo, shell, _ => true);

        Assert.Equal(["d/a=new work"], shell.Deleted);
        Assert.Equal("original", Read(repo, "d/a/b.txt"));
    }

    [Theory]
    [InlineData("d/a/b.txt", null)]
    [InlineData("d/a/deeper/skip.log", "*.log")]
    public async Task Discard_NewFolderWhereAFileWas_RefusesAndChangesNothing(string inTheWay, string? ignore)
    {
        using var repo = NewRepo("d/a", "d/z");
        if (ignore is not null)
        {
            repo.WriteFile(".gitignore", ignore);
            repo.Commit("ignore");
        }

        File.Delete(Full(repo, "d/a"));
        repo.WriteFile(inTheWay, "new work");
        repo.WriteFile("d/z", "changed");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DiscardAsync(repo, new Bin(), path => path is "d/a" or "d/z"));

        Assert.Contains($"'{inTheWay}'", error.Message);
        Assert.Equal("new work", Read(repo, inTheWay));
        Assert.Equal("changed", Read(repo, "d/z"));
    }

    [Fact]
    public async Task Discard_RepositoryWhereAFileWas_Refuses()
    {
        using var repo = NewRepo("d/a");
        File.Delete(Full(repo, "d/a"));
        CreateRepository(repo, "d/a");

        await Assert.ThrowsAsync<InvalidOperationException>(() => DiscardAsync(repo, new Bin(), path => path == "d/a"));

        Assert.Equal("nested work", Read(repo, "d/a/work.txt"));
    }

    [Fact]
    public async Task Discard_JunctionAboveATrackedFile_RefusesAndKeepsTheTarget()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var repo = NewRepo("d/a/b.txt");
        var target = Directory.CreateTempSubdirectory("woodpile-junction-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(target, "b.txt"), "outside work");
            Directory.Delete(Full(repo, "d/a"), recursive: true);
            using (var link = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", Full(repo, "d\\a"), target])
            {
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            })!)
            {
                link.WaitForExit();
                Assert.Equal(0, link.ExitCode);
            }

            var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => new DiscardOps(session, new Bin()).DiscardAsync(["d/a/b.txt"], [], []));

            Assert.Equal("outside work", File.ReadAllText(Path.Combine(target, "b.txt")));
        }
        finally
        {
            Directory.Delete(Full(repo, "d/a"));
            Directory.Delete(target, recursive: true);
        }
    }

    [Fact]
    public async Task Discard_WhenTheBinFails_DoesNotRestore()
    {
        using var repo = NewRepo("a.txt");
        repo.WriteFile("a.txt", "changed");
        repo.WriteFile("new.txt", "new work");

        await Assert.ThrowsAsync<IOException>(() => DiscardAsync(repo, new Bin { Fails = true }, _ => true));

        Assert.Equal("changed", Read(repo, "a.txt"));
    }

    [Fact]
    public async Task Discard_FolderWithANestedRepository_LeavesItAndNamesIt()
    {
        using var repo = NewRepo("src/a.cs");
        repo.WriteFile("src/a.cs", "changed");
        repo.WriteFile("src/new.cs", "new");
        CreateRepository(repo, "src/nested");
        var shell = new Bin();

        var (items, selection) = await DiscardAsync(repo, shell, path => path.StartsWith("src/", StringComparison.Ordinal), fromFolder: true);
        var question = DiscardQuestion.For(items, selection, fromFolder: true, "Recycle Bin")!;

        Assert.Equal(["src/new.cs=new"], shell.Deleted);
        Assert.Equal("nested work", Read(repo, "src/nested/work.txt"));
        Assert.Equal(["src/nested/"], selection.Repositories);
        Assert.Contains("Not touched: src/nested/ (a git repository).", question.Detail);
        Assert.Contains("1 untracked file is moved", question.Detail);
        Assert.Equal(["src/a.cs", "src/new.cs (untracked)"], question.Items);
    }

    [Fact]
    public async Task Discard_NewFolderAroundARepository_KeepsTheRepositoryComplete()
    {
        using var repo = NewRepo("a.txt");
        repo.WriteFile("outer/new.txt", "new");
        CreateRepository(repo, "outer/nested");

        await DiscardAsync(repo, new Bin(), _ => true);

        Assert.False(File.Exists(Full(repo, "outer/new.txt")));
        // Git needs these folders, also when they are empty.
        Assert.True(Directory.Exists(Full(repo, "outer/nested/.git/refs/tags")));
        Assert.True(Directory.Exists(Full(repo, "outer/nested/.git/objects/info")));
    }

    [Fact]
    public async Task Discard_OnlyANestedRepository_RemovesItAndCallsItARepository()
    {
        using var repo = NewRepo("src/a.cs");
        CreateRepository(repo, "src/nested");
        var shell = new Bin();

        var (items, selection) = await DiscardAsync(repo, shell, _ => true);
        var question = DiscardQuestion.For(items, selection, fromFolder: false, "Recycle Bin")!;

        Assert.False(Directory.Exists(Full(repo, "src/nested")));
        Assert.Equal("Delete the git repository 'src/nested/'?", question.Question);
    }

    [Fact]
    public async Task Discard_IntentToAddFile_MovesItToTheBinAndRemovesTheEntry()
    {
        using var repo = NewRepo("src/a.cs");
        repo.WriteFile("src/new.cs", "new work");
        repo.Run("add", "-N", "--", "src/new.cs");
        var shell = new Bin();

        var (items, selection) = await DiscardAsync(repo, shell, _ => true);

        Assert.Equal(["src/new.cs=new work"], shell.Deleted);
        Assert.False(File.Exists(Full(repo, "src/new.cs")));
        Assert.Empty(repo.Run("status", "--porcelain").StandardOutput);
        Assert.Equal("Delete file", DiscardQuestion.For(items, selection, fromFolder: false, "Recycle Bin")!.Title);
    }

    [Fact]
    public async Task Discard_MovedFileWithIntentToAdd_KeepsTheNewContentInTheBin()
    {
        using var repo = NewRepo("old.cs");
        File.Move(Full(repo, "old.cs"), Full(repo, "new.cs"));
        repo.Run("add", "-N", "--", "new.cs");
        var shell = new Bin();

        await DiscardAsync(repo, shell, _ => true);

        Assert.Equal(["new.cs=original"], shell.Deleted);
        Assert.False(File.Exists(Full(repo, "new.cs")));
    }

    [Fact]
    public async Task ReadFilesWithConflictMarkers_NamesOnlyTheFilesThatStillHaveThem()
    {
        using var repo = NewRepo("a.cs", "b.cs");
        repo.Branch("side");
        repo.WriteFile("a.cs", "mine");
        repo.WriteFile("b.cs", "mine");
        repo.Commit("mine");
        repo.Checkout("side");
        repo.WriteFile("a.cs", "theirs");
        repo.WriteFile("b.cs", "theirs");
        repo.Commit("theirs");
        await repo.Runner.RunAsync(repo.RepoPath, ["merge", "main"], new() { ThrowOnError = false });
        repo.WriteFile("b.cs", "solved");

        var files = await new MergeOps(repo.Runner).ReadFilesWithConflictMarkersAsync(repo.RepoPath, ["a.cs", "b.cs"]);

        Assert.Equal(["a.cs"], files);
    }

    private static TempRepo NewRepo(params string[] files)
    {
        var repo = new TempRepo();
        repo.Run("config", "core.autocrlf", "false");
        foreach (var file in files)
        {
            repo.WriteFile(file, "original");
        }

        repo.Commit("initial");
        return repo;
    }

    private static void CreateRepository(TempRepo repo, string path)
    {
        repo.WriteFile($"{path}/work.txt", "nested work");
        repo.Run("init", "--quiet", Full(repo, path));
        repo.Run("-C", Full(repo, path), "add", "-A");
        repo.Run("-C", Full(repo, path), "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "--quiet", "-m", "nested");
    }

    private static async Task<(IReadOnlyList<FileChangeItem> Items, DiscardSelection Selection)> DiscardAsync(
        TempRepo repo,
        Bin shell,
        Func<string, bool> selected,
        bool fromFolder = false)
    {
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var items = (await session.ReadStatusAsync()).Changes
            .Where(change => !change.IsStaged && selected(change.Path))
            .Select(change => new FileChangeItem(change.Path, change.OldPath, Letter(change.Status), IsStaged: false))
            .ToList();
        var selection = await DiscardTargets.ForSelectionAsync(items, folder => session.ReadUntrackedFilesAsync(folder), fromFolder);
        await new DiscardOps(session, shell).DiscardAsync(
            selection.Tracked, selection.UntrackedFiles, selection.UntrackedFolders, selection.IntentToAdd);
        return (items, selection);
    }

    private static char Letter(FileChangeStatus status) => status switch
    {
        FileChangeStatus.Added => 'A',
        FileChangeStatus.Deleted => 'D',
        FileChangeStatus.Renamed => 'R',
        FileChangeStatus.Untracked => '?',
        _ => 'M',
    };

    private static string Full(TempRepo repo, string path) => Path.Combine(repo.RepoPath, path);

    private static string Read(TempRepo repo, string path) =>
        File.Exists(Full(repo, path)) ? File.ReadAllText(Full(repo, path)) : "(gone)";

    private sealed class Bin : IPlatformShell
    {
        public List<string> Deleted { get; } = [];

        public bool Fails { get; init; }

        public void OpenFolder(string path) { }

        public void OpenFile(string path) { }

        public void OpenUrl(string url) { }

        public void OpenInEditor(string? command, string path) { }

        public void OpenTerminal(string path, string? command = null) { }

        public void DeleteToRecycleBin(string path)
        {
            if (Fails)
            {
                throw new IOException("The bin is full.");
            }

            var name = path.TrimEnd('/', '\\');
            if (File.Exists(name))
            {
                var root = name;
                while (!Directory.Exists(Path.Combine(root, ".git")))
                {
                    root = Path.GetDirectoryName(root)!;
                }

                Deleted.Add($"{Path.GetRelativePath(root, name).Replace('\\', '/')}={File.ReadAllText(name)}");
                File.Delete(name);
            }
            else if (Directory.Exists(name))
            {
                foreach (var file in Directory.EnumerateFiles(name, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Deleted.Add(Path.GetFileName(name) + "/");
                Directory.Delete(name, recursive: true);
            }
        }
    }
}
