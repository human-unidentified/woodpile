using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class StashFolderLossGitTests
{
    [Theory]
    [InlineData("untracked", false, "a/new.txt")]
    [InlineData("untracked", true, "a/new.txt")]
    [InlineData("partly staged", false, "a/other.txt")]
    [InlineData("partly staged", true, null)]
    [InlineData("unstaged in the index", true, null)]
    [InlineData("ignored", false, "a/x.ign")]
    [InlineData("ignored", true, "a/x.ign")]
    [InlineData("staged", false, null)]
    [InlineData("staged", true, null)]
    [InlineData("unstaged in the index", false, "a/new.txt")]
    [InlineData("empty", false, null)]
    [InlineData("empty", true, null)]
    public async Task Stash_OfAFolderInPlaceOfAFile_RefusesOnlyWhenFilesWouldBeLost(string content, bool includeUntracked, string? lost)
    {
        using var repo = CreateRepo();
        File.Delete(FullPath(repo, "a"));
        Directory.CreateDirectory(FullPath(repo, "a"));
        var file = content switch
        {
            "ignored" => "a/x.ign",
            "empty" => null,
            _ => "a/new.txt",
        };
        if (file is not null)
        {
            repo.WriteFile(file, "new\n");
        }

        if (content == "partly staged")
        {
            repo.Run("add", "--", "a/new.txt");
            repo.WriteFile("a/other.txt", "new\n");
        }
        else if (content == "staged")
        {
            repo.Run("add", "-A", "--", "a");
        }
        else if (content == "unstaged in the index")
        {
            repo.Run("rm", "--quiet", "--cached", "--", "a");
        }

        Task StashAsync() => new StashOps(repo.Runner).CreateAsync(repo.RepoPath, includeUntracked: includeUntracked);

        if (lost is null)
        {
            await StashAsync();
            Assert.NotEmpty(repo.Run("stash", "list").StandardOutput);
            repo.Run("stash", "pop", "--quiet", "--index");
            if (file is not null)
            {
                Assert.Equal("new\n", File.ReadAllText(FullPath(repo, file)));
            }
        }
        else
        {
            await AssertRefusedAsync(repo, StashAsync, lost);
        }
    }

    [Theory]
    [InlineData(false, false, "d")]
    [InlineData(true, false, null)]
    [InlineData(true, true, "d")]
    public async Task Stash_OfAFileInPlaceOfAFolder_RefusesOnlyWhenItWouldBeLost(bool includeUntracked, bool ignored, string? lost)
    {
        using var repo = CreateRepo();
        Directory.Delete(FullPath(repo, "d"), recursive: true);
        repo.WriteFile("d", "new\n");
        if (ignored)
        {
            File.AppendAllText(FullPath(repo, ".git/info/exclude"), "/d\n");
        }

        Task StashAsync() => new StashOps(repo.Runner).CreateAsync(repo.RepoPath, includeUntracked: includeUntracked);

        if (lost is null)
        {
            await StashAsync();
            Assert.Equal("new\n", repo.Run("show", "stash@{0}^3:d").StandardOutput);
        }
        else
        {
            await AssertRefusedAsync(repo, StashAsync, lost);
        }
    }

    [Theory]
    [InlineData("a", "a/")]
    [InlineData("a/sub", "a/sub/")]
    public async Task Stash_OfARepositoryInPlaceOfAFile_Refuses(string repository, string lost)
    {
        using var repo = CreateRepo();
        File.Delete(FullPath(repo, "a"));
        Directory.CreateDirectory(FullPath(repo, repository));
        repo.Run("init", "--quiet", "--", repository);
        repo.WriteFile(repository + "/new.txt", "new\n");

        await AssertRefusedAsync(repo, () => new StashOps(repo.Runner).CreateAsync(repo.RepoPath, includeUntracked: true), lost);

        Assert.True(Directory.Exists(FullPath(repo, repository + "/.git")));
    }

    [Fact]
    public async Task Stash_OfAFolderWithAnotherLetterCase_Refuses()
    {
        if (OperatingSystem.IsLinux())
        {
            return;
        }

        using var repo = CreateRepo();
        File.Delete(FullPath(repo, "a"));
        repo.WriteFile("A/new.txt", "new\n");

        await AssertRefusedAsync(repo, () => new StashOps(repo.Runner).CreateAsync(repo.RepoPath), "A/new.txt");
    }

    [Fact]
    public async Task Stash_OfOrdinaryChanges_IsNotRefused()
    {
        using var repo = CreateRepo();
        repo.WriteFile("a", "changed\n");
        File.Delete(FullPath(repo, "keep"));
        Directory.Delete(FullPath(repo, "d"), recursive: true);
        repo.WriteFile("new/file.txt", "new\n");
        repo.WriteFile("new/x.ign", "ignored\n");

        await new StashOps(repo.Runner).CreateAsync(repo.RepoPath, includeUntracked: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEmpty(repo.Run("stash", "list").StandardOutput);
        Assert.Equal("ignored\n", File.ReadAllText(FullPath(repo, "new/x.ign")));
    }

    [Theory]
    [InlineData("merge", "merge.autostash", "true")]
    [InlineData("rebase", "rebase.autostash", "true")]
    [InlineData("rebase up to date", "rebase.autostash", "true")]
    [InlineData("pull merge", "merge.autostash", "true")]
    [InlineData("pull merge", "pull.autostash", "true")]
    [InlineData("pull rebase", "rebase.autostash", "true")]
    [InlineData("pull rebase", "pull.autostash", "true")]
    public async Task Autostash_ThatWouldLoseFiles_IsRefused(string operation, string key, string value)
    {
        using var repo = CreateRepo(operation);
        repo.Run("config", key, value);
        ReplaceFileWithFolder(repo);

        await AssertRefusedAsync(repo, () => RunAsync(repo, operation), "a/new.txt");
    }

    [Theory]
    [InlineData("merge", null, null)]
    [InlineData("merge up to date", "merge.autostash", "true")]
    [InlineData("pull merge up to date", "merge.autostash", "true")]
    [InlineData("pull rebase up to date", "rebase.autostash", "true")]
    [InlineData("pull merge", "pull.autostash", "false")]
    public async Task Operation_WithoutAutostash_IsNotRefused(string operation, string? key, string? value)
    {
        using var repo = CreateRepo(operation);
        if (key is not null)
        {
            repo.Run("config", key, value!);
        }

        if (value == "false")
        {
            repo.Run("config", "merge.autostash", "true");
        }

        ReplaceFileWithFolder(repo);

        await RunAsync(repo, operation);

        Assert.Equal("new\n", File.ReadAllText(FullPath(repo, "a/new.txt")));
    }

    [Fact]
    public async Task RestoreBackup_WhoseStashWouldLoseFiles_IsRefused()
    {
        using var repo = CreateRepo();
        var operations = new RewriteOps(repo.Runner);
        repo.WriteFile("local.ign", "1\n");
        repo.Run("add", "--force", "--", "local.ign");
        repo.Run("commit", "--quiet", "-m", "Track the ignored file");
        var backup = await operations.CreateBackupAsync(repo.RepoPath, null, TestContext.Current.CancellationToken);
        repo.Run("rm", "--quiet", "--", "local.ign");
        repo.Commit("Later");
        // An ignored file in the way goes into the index before the stash, so the check must run before that.
        repo.WriteFile("local.ign", "mine\n");
        ReplaceFileWithFolder(repo);

        await AssertRefusedAsync(
            repo, () => operations.UndoBackupAsync(repo.RepoPath, backup.RefName, stashLocalChanges: true), "a/new.txt");
    }

    [Fact]
    public async Task HistoryEdit_WhoseAutostashWouldLoseFiles_IsRefused()
    {
        using var repo = CreateRepo("rebase");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        ReplaceFileWithFolder(repo);

        await AssertRefusedAsync(
            repo, () => new RewriteOps(repo.Runner).DropAsync(repo.RepoPath, head, AppExecutableLocator.Locate()), "a/new.txt");
    }

    [Theory]
    [InlineData("merge", false)]
    [InlineData("rebase", false)]
    [InlineData("history edit", false)]
    [InlineData("merge", true)]
    [InlineData("rebase", true)]
    [InlineData("history edit", true)]
    public async Task Autostash_OfAStagedNewPath_ThatWouldLoseAnIgnoredFile_IsRefused(string operation, bool fileInPlaceOfFolder)
    {
        using var repo = CreateRepo(operation == "merge" ? "merge" : "rebase");
        // A history edit always uses "--autostash".
        if (operation != "history edit")
        {
            repo.Run("config", operation + ".autostash", "true");
        }

        var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var lost = ReplaceStagedPath(repo, fileInPlaceOfFolder);

        await AssertRefusedAsync(
            repo,
            () => operation == "history edit"
                ? new RewriteOps(repo.Runner).DropAsync(repo.RepoPath, head, AppExecutableLocator.Locate())
                : RunAsync(repo, operation),
            lost);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Stash_OfAStagedNewPath_KeepsTheIgnoredFile(bool includeUntracked, bool fileInPlaceOfFolder)
    {
        using var repo = CreateRepo();
        var kept = ReplaceStagedPath(repo, fileInPlaceOfFolder);

        await new StashOps(repo.Runner).CreateAsync(repo.RepoPath, includeUntracked: includeUntracked, cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEmpty(repo.Run("stash", "list").StandardOutput);
        Assert.Equal("mine\n", File.ReadAllText(FullPath(repo, kept)));
    }

    [Fact]
    public async Task Stash_OfALinkToARepositoryInPlaceOfAFile_IsNotRefused()
    {
        using var repo = CreateRepo();
        repo.Run("config", "core.symlinks", "true");
        var target = Directory.CreateTempSubdirectory("woodpile-link-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(target, ".git"));
            File.Delete(FullPath(repo, "a"));
            try
            {
                Directory.CreateSymbolicLink(FullPath(repo, "a"), target);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // This machine cannot create symbolic links.
                return;
            }

            await new StashOps(repo.Runner).CreateAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

            Assert.NotEmpty(repo.Run("stash", "list").StandardOutput);
            Assert.True(Directory.Exists(Path.Combine(target, ".git")));
        }
        finally
        {
            TestDirectory.Delete(target);
        }
    }

    /// <summary>A path that only the index has changes places with an ignored file.</summary>
    /// <returns>The ignored file.</returns>
    private static string ReplaceStagedPath(TempRepo repo, bool fileInPlaceOfFolder)
    {
        if (fileInPlaceOfFolder)
        {
            repo.WriteFile("out.ign/f", "staged\n");
            repo.Run("add", "--force", "--", "out.ign/f");
            Directory.Delete(FullPath(repo, "out.ign"), recursive: true);
            repo.WriteFile("out.ign", "mine\n");
            return "out.ign";
        }

        repo.WriteFile("n", "staged\n");
        repo.Run("add", "--", "n");
        File.Delete(FullPath(repo, "n"));
        repo.WriteFile("n/x.ign", "mine\n");
        return "n/x.ign";
    }

    private static Task RunAsync(TempRepo repo, string operation) => operation switch
    {
        "merge" or "merge up to date" => new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "side"),
        "rebase" or "rebase up to date" => new MergeOps(repo.Runner).RebaseAsync(repo.RepoPath, "side"),
        _ => new RemoteOps(repo.Runner).PullWithOptionsAsync(
            repo.RepoPath, new PullOptions(Rebase: operation.StartsWith("pull rebase", StringComparison.Ordinal))),
    };

    // "main" follows "side". Without "up to date" each has its own commit.
    private static TempRepo CreateRepo(string operation = "")
    {
        var repo = CreateRepo();
        repo.Branch("side");
        repo.Run("config", "branch.main.remote", ".");
        repo.Run("config", "branch.main.merge", "refs/heads/side");
        if (operation.EndsWith("up to date", StringComparison.Ordinal))
        {
            // A rebase makes its autostash also when the branch only has own commits. A pull of the same commit does not.
            if (!operation.StartsWith("pull", StringComparison.Ordinal))
            {
                repo.WriteFile("main.txt", "main\n");
                repo.Commit("Main");
            }

            return repo;
        }

        repo.Checkout("side");
        repo.WriteFile("side.txt", "side\n");
        repo.Commit("Side");
        repo.Checkout("main");
        repo.WriteFile("main.txt", "main\n");
        repo.Commit("Main");
        return repo;
    }

    private static TempRepo CreateRepo()
    {
        var repo = new TempRepo();
        repo.Run("config", "core.autocrlf", "false");
        repo.WriteFile(".gitignore", "*.ign\n");
        repo.WriteFile("a", "old\n");
        repo.WriteFile("d/f", "1\n");
        repo.WriteFile("keep", "1\n");
        repo.Commit("Base");
        return repo;
    }

    private static void ReplaceFileWithFolder(TempRepo repo)
    {
        File.Delete(FullPath(repo, "a"));
        repo.WriteFile("a/new.txt", "new\n");
    }

    private static string FullPath(TempRepo repo, string path) => Path.Combine(repo.RepoPath, path);

    private static async Task AssertRefusedAsync(TempRepo repo, Func<Task> operation, string lost)
    {
        var before = Snapshot(repo);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(operation);

        Assert.StartsWith("No files were changed.", error.Message, StringComparison.Ordinal);
        Assert.Contains(lost, error.Message, StringComparison.Ordinal);
        Assert.Equal(before, Snapshot(repo));
    }

    private static string Snapshot(TempRepo repo)
    {
        var files = Directory.EnumerateFiles(repo.RepoPath, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(repo.RepoPath, path).Replace('\\', '/'))
            .Where(path => !path.StartsWith(".git/", StringComparison.Ordinal) && !path.Contains("/.git/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(path => $"{path}={File.ReadAllText(Path.Combine(repo.RepoPath, path))}");
        return string.Join('\n', files)
            + repo.Run("rev-parse", "HEAD").StandardOutput
            + repo.Run("diff", "--cached", "--raw").StandardOutput
            + repo.Run("stash", "list").StandardOutput;
    }
}
