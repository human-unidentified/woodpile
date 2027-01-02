using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class BranchCompareDiffGitTests
{
    [Fact]
    public async Task TypeChange_RegularFileToSymlink_ShowsBothBlocks()
    {
        using var repo = new TempRepo();
        repo.WriteFile("link.txt", "regular content\n");
        repo.Commit("Base");
        repo.Run("switch", "--quiet", "-c", "feature");
        File.Delete(Path.Combine(repo.RepoPath, "link.txt"));
        var oid = await HashBlobAsync(repo, "target.txt");
        repo.Run("update-index", "--add", "--cacheinfo", $"120000,{oid},link.txt");
        repo.Run("commit", "--quiet", "-m", "Replace with symlink");
        repo.Run("switch", "--quiet", "main");
        repo.WriteFile("main.txt", "main\n");
        repo.Commit("Main");
        var ui = new InlineUiDispatcher();

        using var vm = await CompareAsync(repo, ui);

        Assert.Equal("link.txt", vm.DiffHeader);
        Assert.NotNull(vm.DiffLines);
        Assert.Contains(vm.DiffLines!, line => line.Kind == DiffLineKind.Removed && line.Text == "regular content");
        Assert.Contains(vm.DiffLines!, line => line.Kind == DiffLineKind.Added && line.Text == "target.txt");
    }

    [Fact]
    public async Task ChangedImage_ShowsBothVersions()
    {
        using var repo = new TempRepo();
        var path = Path.Combine(repo.RepoPath, "logo.png");
        File.WriteAllBytes(path, [0x89, 0, 1]);
        repo.Commit("Base");
        repo.Run("switch", "--quiet", "-c", "feature");
        File.WriteAllBytes(path, [0x89, 0, 2]);
        repo.Commit("Change the logo");
        repo.Run("switch", "--quiet", "main");
        var ui = new InlineUiDispatcher();

        using var vm = await CompareAsync(repo, ui);

        var image = Assert.Single(vm.DiffImages!);
        Assert.Equal([0x89, 0, 1], image.Before!.Content);
        Assert.Equal([0x89, 0, 2], image.After!.Content);
        Assert.Empty(vm.DiffLines!);
    }

    [Fact]
    public async Task ModeOnlyChange_ShowsTheModeChangeLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("script.sh", "echo hi\n");
        repo.Commit("Base");
        repo.Run("switch", "--quiet", "-c", "feature");
        repo.Run("update-index", "--chmod=+x", "script.sh");
        repo.Run("commit", "--quiet", "-m", "Make executable");
        // On filesystems with executable bits, the worktree file is still not executable.
        repo.Run("checkout", "--", "script.sh");
        repo.Run("switch", "--quiet", "main");
        repo.WriteFile("main.txt", "main\n");
        repo.Commit("Main");
        var ui = new InlineUiDispatcher();

        using var vm = await CompareAsync(repo, ui);

        Assert.Equal("script.sh", vm.DiffHeader);
        Assert.NotNull(vm.DiffLines);
        Assert.Contains(vm.DiffLines!, line => line.Kind == DiffLineKind.Message
            && line.Text.Contains("File mode changed", StringComparison.Ordinal)
            && line.Text.Contains("100644", StringComparison.Ordinal)
            && line.Text.Contains("100755", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeletedFilePath_DoesNotIncludeAnotherPathWithTheSamePrefixOrCompeteWithARename()
    {
        using var repo = new TempRepo();
        var shared = string.Join('\n', Enumerable.Range(1, 8).Select(number => $"common {number}")) + "\n";
        repo.WriteFile("docs", shared + "old a\nold b\n");
        repo.WriteFile("other/guide.txt", shared + "new a\nnew b\n");
        repo.Commit("Base");
        repo.Run("switch", "--quiet", "-c", "feature");
        File.Delete(Path.Combine(repo.RepoPath, "docs"));
        Directory.CreateDirectory(Path.Combine(repo.RepoPath, "docs"));
        File.Move(Path.Combine(repo.RepoPath, "other", "guide.txt"), Path.Combine(repo.RepoPath, "docs", "guide.txt"));
        repo.Commit("Replace docs with moved guide");
        repo.Run("switch", "--quiet", "main");
        repo.WriteFile("main.txt", "main\n");
        repo.Commit("Main");
        var ui = new InlineUiDispatcher();

        using var vm = await CompareAsync(repo, ui);
        Assert.Contains(vm.ChangedFiles, file => file.Path == "docs" && file.Status == FileChangeStatus.Deleted);
        var renamed = Assert.Single(vm.ChangedFiles, file =>
            file.Status == FileChangeStatus.Renamed
            && file.Path == "docs/guide.txt"
            && file.OldPath == "other/guide.txt");
        var deleted = vm.FileRows!.Cast<ITreeRow>().OfType<CommitFileRow>()
            .Single(row => row.File.Path == "docs" && row.File.IsDeleted);

        vm.SelectedFileRow = deleted;
        await ui.WaitForObservedAsync();

        Assert.Equal("docs", vm.DiffHeader);
        Assert.NotNull(vm.DiffLines);
        Assert.Contains(vm.DiffLines!, line => line.Text == "old a");
        Assert.DoesNotContain(vm.DiffLines!, line => line.Text.Contains("new a", StringComparison.Ordinal));
        Assert.DoesNotContain(vm.DiffLines!, line => line.Text.Contains("docs/guide.txt", StringComparison.Ordinal));

        var renameRow = vm.FileRows!.Cast<ITreeRow>().OfType<CommitFileRow>()
            .Single(row => row.File.Status == FileChangeStatus.Renamed && row.File.Path == renamed.Path);
        vm.SelectedFileRow = renameRow;
        await ui.WaitForObservedAsync();

        Assert.Equal("other/guide.txt -> docs/guide.txt", vm.DiffHeader);
        Assert.NotNull(vm.DiffLines);
        Assert.Contains(vm.DiffLines!, line => line.Text.Contains("Renamed from other/guide.txt", StringComparison.Ordinal));
        Assert.DoesNotContain(vm.DiffLines!, line => line.Text == "old a");
    }

    [Fact]
    public async Task RenamePairing_FileToDirectoryCollision_ShowsTheSelectedRenameDiff()
    {
        using var repo = new TempRepo();
        var common = Enumerable.Range(1, 10).Select(number => $"A{number}").ToArray();
        repo.WriteFile("source", string.Join('\n', ["A1", "A2", "A3", "A4", "A5", "A6", "S7", "S8", "S9", "S10"]) + "\n");
        repo.WriteFile("target/a", string.Join('\n', common) + "\n");
        repo.Commit("Base");
        repo.Run("switch", "--quiet", "-c", "feature");
        File.Delete(Path.Combine(repo.RepoPath, "source"));
        Directory.Delete(Path.Combine(repo.RepoPath, "target"), recursive: true);
        repo.WriteFile("target", string.Join('\n', ["A1", "A2", "A3", "A4", "A5", "A6", "A7", "T8", "T9", "T10"]) + "\n");
        repo.WriteFile("elsewhere", string.Join('\n', ["A1", "A2", "A3", "A4", "A5", "A6", "A7", "A8", "A9", "E10"]) + "\n");
        repo.Commit("Move files");
        repo.Run("switch", "--quiet", "main");
        repo.WriteFile("main.txt", "main\n");
        repo.Commit("Main");
        var ui = new InlineUiDispatcher();

        using var vm = await CompareAsync(repo, ui);
        Assert.Contains(vm.ChangedFiles, file =>
            file.Status == FileChangeStatus.Renamed && file.OldPath == "target/a" && file.Path == "elsewhere");
        Assert.Contains(vm.ChangedFiles, file =>
            file.Status == FileChangeStatus.Renamed && file.OldPath == "source" && file.Path == "target");
        Assert.DoesNotContain(vm.ChangedFiles, file => file.Status == FileChangeStatus.Deleted && file.Path == "source");

        var rename = vm.FileRows!.Cast<ITreeRow>().OfType<CommitFileRow>()
            .Single(row => row.File.Status == FileChangeStatus.Renamed && row.File.OldPath == "source");
        vm.SelectedFileRow = rename;
        await ui.WaitForObservedAsync();

        Assert.Equal("source -> target", vm.DiffHeader);
        Assert.NotNull(vm.DiffLines);
        Assert.Contains(vm.DiffLines!, line => line.Kind == DiffLineKind.Removed && line.Text == "S7");
        Assert.Contains(vm.DiffLines!, line => line.Kind == DiffLineKind.Added && line.Text == "T8");
        Assert.DoesNotContain(vm.DiffLines!, line => line.Text == "No changes for this file.");

        var otherRename = vm.FileRows!.Cast<ITreeRow>().OfType<CommitFileRow>()
            .Single(row => row.File.Status == FileChangeStatus.Renamed && row.File.OldPath == "target/a");
        vm.SelectedFileRow = otherRename;
        await ui.WaitForObservedAsync();

        Assert.Equal("target/a -> elsewhere", vm.DiffHeader);
        Assert.NotNull(vm.DiffLines);
        Assert.Contains(vm.DiffLines!, line => line.Kind == DiffLineKind.Removed && line.Text == "A10");
        Assert.Contains(vm.DiffLines!, line => line.Kind == DiffLineKind.Added && line.Text == "E10");
    }

    [Fact]
    public async Task PreviewCommit_ShowsFirstParentChangesOfAMergeCommit_WithoutChangingGit()
    {
        using var repo = new TempRepo();
        repo.WriteFile("base.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "--quiet", "-c", "feature");
        repo.WriteFile("feature.txt", "feature\n");
        repo.Commit("Feature");
        repo.Run("switch", "--quiet", "main");
        repo.WriteFile("main.txt", "main content\n");
        repo.Commit("Main");
        repo.Run("switch", "--quiet", "feature");
        repo.Run("merge", "--no-ff", "--quiet", "main", "-m", "Merge main");
        var ui = new InlineUiDispatcher();
        var before = GitState(repo);

        using var vm = await CompareAsync(repo, ui);
        var merge = vm.SelectedCommits.Single(commit => commit.Subject == "Merge main");

        vm.PreviewCommit(merge);
        await ui.WaitForObservedAsync();

        Assert.True(vm.IsPreviewingCommit);
        var file = Assert.Single(vm.ChangedFiles);
        Assert.Equal("main.txt", file.Path);
        Assert.Equal("main.txt", vm.DiffHeader);
        Assert.NotNull(vm.DiffLines);
        Assert.Contains(vm.DiffLines!, line => line.Kind == DiffLineKind.Added && line.Text == "main content");
        Assert.Equal(before, GitState(repo));

        vm.ShowBranchChanges();
        await ui.WaitForObservedAsync();
        Assert.False(vm.IsPreviewingCommit);
        Assert.Contains(vm.ChangedFiles, change => change.Path == "feature.txt");
    }

    [Fact]
    public async Task PreviewCommit_Rename_ShowsTheRenameDiff()
    {
        using var repo = new TempRepo();
        repo.WriteFile("old.txt", string.Join('\n', Enumerable.Range(1, 10).Select(number => $"line {number}")) + "\n");
        repo.Commit("Base");
        repo.Run("switch", "--quiet", "-c", "feature");
        repo.Run("mv", "old.txt", "new.txt");
        repo.WriteFile("new.txt", string.Join('\n', Enumerable.Range(1, 10).Select(number => number == 1 ? "line one" : $"line {number}")) + "\n");
        repo.Run("add", "--", "new.txt");
        repo.Commit("Rename file");
        repo.Run("switch", "--quiet", "main");
        repo.WriteFile("main.txt", "main\n");
        repo.Commit("Main");
        var ui = new InlineUiDispatcher();

        using var vm = await CompareAsync(repo, ui);
        var rename = vm.SelectedCommits.Single(commit => commit.Subject == "Rename file");

        vm.PreviewCommit(rename);
        await ui.WaitForObservedAsync();

        var change = Assert.Single(vm.ChangedFiles);
        Assert.Equal(("new.txt", "old.txt", FileChangeStatus.Renamed), (change.Path, change.OldPath, change.Status));
        Assert.Equal("old.txt -> new.txt", vm.DiffHeader);
        Assert.NotNull(vm.DiffLines);
        Assert.Contains(vm.DiffLines!, line => line.Kind == DiffLineKind.Removed && line.Text == "line 1");
        Assert.Contains(vm.DiffLines!, line => line.Kind == DiffLineKind.Added && line.Text == "line one");
        Assert.DoesNotContain(vm.DiffLines!, line => line.Text == "No changes for this file.");
    }

    private static string GitState(TempRepo repo) => string.Join(
        "\n---\n",
        repo.Run("rev-parse", "HEAD").StandardOutput,
        repo.Run("status", "--porcelain").StandardOutput,
        repo.Run("for-each-ref", "--format=%(refname) %(objectname)").StandardOutput,
        repo.Run("diff").StandardOutput,
        repo.Run("diff", "--cached").StandardOutput);

    private static async Task<string> HashBlobAsync(TempRepo repo, string content)
    {
        var result = await repo.Runner.RunAsync(
            repo.RepoPath,
            ["hash-object", "-w", "--stdin"],
            new GitOptions { StandardInput = content });
        return result.StandardOutput.Trim();
    }

    private static async Task<BranchCompareViewModel> CompareAsync(TempRepo repo, InlineUiDispatcher ui)
    {
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var ops = new BranchCompareOps(repo.Runner);
        var history = new FileHistoryOps(repo.Runner);
        var mainSha = repo.Run("rev-parse", "main").StandardOutput.Trim();
        var featureSha = repo.Run("rev-parse", "feature").StandardOutput.Trim();
        var vm = new BranchCompareViewModel(
            session,
            ui,
            syntax: null,
            fileLog: null,
            new DiffDisplayViewModel(),
            "main",
            mainSha,
            "feature",
            featureSha,
            () => true,
            readMergeBase: (current, selected, token) => ops.ReadMergeBaseAsync(repo.RepoPath, current, selected, token),
            readCommits: (current, selected, token) => ops.ReadCommitsAsync(repo.RepoPath, current, selected, token),
            readFileChanges: (baseSha, selected, token) => ops.ReadFileChangesAsync(repo.RepoPath, baseSha, selected, token),
            readFileDiff: (baseSha, selected, path, oldPath, whitespace, budget, token) =>
                ops.ReadFileDiffAsync(repo.RepoPath, baseSha, selected, path, oldPath, whitespace, budget, token),
            readCommitFileChanges: (sha, token) => session.ReadCommitFileChangesAsync(sha, token),
            readCommitFileDiff: (sha, path, oldPath, whitespace, budget, token) =>
                history.ReadCommitDiffBoundedAsync(
                    repo.RepoPath, sha, budget, path, oldPath, whitespace, token),
            readFileDiffForFile: (baseSha, selected, file, whitespace, budget, token) =>
                file.Change is { } change
                    ? ops.ReadFileDiffAsync(repo.RepoPath, baseSha, selected, change, whitespace, budget, token)
                    : ops.ReadFileDiffAsync(
                        repo.RepoPath,
                        baseSha,
                        selected,
                        file.Path,
                        file.OldPath,
                        file.Status,
                        whitespace,
                        budget,
                        token));
        await vm.LoadAsync();
        await ui.WaitForObservedAsync();
        return vm;
    }
}
