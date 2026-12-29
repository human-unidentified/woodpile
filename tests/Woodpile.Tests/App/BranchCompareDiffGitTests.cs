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
    public async Task ModeOnlyChange_ShowsTheModeChangeLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("script.sh", "echo hi\n");
        repo.Commit("Base");
        repo.Run("switch", "--quiet", "-c", "feature");
        repo.Run("update-index", "--chmod=+x", "script.sh");
        repo.Run("commit", "--quiet", "-m", "Make executable");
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
    public async Task DeletedFilePath_DoesNotIncludeAnotherPathWithTheSamePrefix()
    {
        using var repo = new TempRepo();
        repo.WriteFile("docs", "old docs file\n");
        repo.Commit("Base");
        repo.Run("switch", "--quiet", "-c", "feature");
        File.Delete(Path.Combine(repo.RepoPath, "docs"));
        repo.WriteFile("docs/guide.txt", "guide content\n");
        repo.Commit("Replace file with folder");
        repo.Run("switch", "--quiet", "main");
        repo.WriteFile("main.txt", "main\n");
        repo.Commit("Main");
        var ui = new InlineUiDispatcher();

        using var vm = await CompareAsync(repo, ui);
        Assert.Contains(vm.ChangedFiles, file => file.Path == "docs" && file.Status == FileChangeStatus.Deleted);
        Assert.Contains(vm.ChangedFiles, file => file.Path == "docs/guide.txt");
        var deleted = vm.FileRows!.Cast<ITreeRow>().OfType<CommitFileRow>()
            .Single(row => row.File.Path == "docs" && row.File.IsDeleted);

        vm.SelectedFileRow = deleted;
        await ui.WaitForObservedAsync();

        Assert.Equal("docs", vm.DiffHeader);
        Assert.NotNull(vm.DiffLines);
        Assert.Contains(vm.DiffLines!, line => line.Text == "old docs file");
        Assert.DoesNotContain(vm.DiffLines!, line => line.Text.Contains("guide content", StringComparison.Ordinal));
        Assert.DoesNotContain(vm.DiffLines!, line => line.Text.Contains("docs/guide.txt", StringComparison.Ordinal));
    }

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
                ops.ReadFileDiffAsync(repo.RepoPath, baseSha, selected, path, oldPath, whitespace, budget, token));
        await vm.LoadAsync();
        await ui.WaitForObservedAsync();
        return vm;
    }
}
