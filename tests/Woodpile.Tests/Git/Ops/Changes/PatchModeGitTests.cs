using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class PatchModeGitTests
{
    private const string Script = "one\ntwo\nthree\n";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NewExecutableFileWithIntentToAdd_Stage(bool wholeHunk)
    {
        using var repo = NewRepo();
        repo.WriteFile("run.sh", Script);
        // "update-index --chmod" would stage the content and drop the intent to add.
        repo.Run("add", "-N", "--chmod=+x", "run.sh");

        await ApplyAsync(repo, "run.sh", unstage: false, wholeHunk ? null : "two");

        Assert.Equal(wholeHunk ? "100755 run.sh: " + Script : "100755 run.sh: two\n", Index(repo, "run.sh"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeletedExecutableFileInIndex_Unstage(bool wholeHunk)
    {
        using var repo = NewRepo();
        CommitExecutable(repo, "run.sh", Script);
        repo.Run("rm", "--quiet", "--cached", "run.sh");

        await ApplyAsync(repo, "run.sh", unstage: true, wholeHunk ? null : "two");

        Assert.Equal(wholeHunk ? "100755 run.sh: " + Script : "100755 run.sh: two\n", Index(repo, "run.sh"));
    }

    [Fact]
    public async Task DeletedLinkInIndex_UnstageHunk_RestoresTheLink()
    {
        using var repo = NewRepo();
        CommitEntry(repo, "120000", "link", "target");
        repo.Run("rm", "--quiet", "--cached", "link");

        await ApplyAsync(repo, "link", unstage: true, null);

        Assert.Equal("120000 link: target", Index(repo, "link"));
    }

    [Fact]
    public async Task NewLinkInIndex_UnstageHunk_RemovesIt()
    {
        using var repo = NewRepo();
        AddEntry(repo, "120000", "link", "target");

        await ApplyAsync(repo, "link", unstage: true, null);

        Assert.Equal("", Index(repo, "link"));
    }

    [Fact]
    public Task ChangedLinkInIndex_TheTabTurnsOffLineActions() => UiThread.Run(async () =>
    {
        using var repo = NewRepo();
        CommitEntry(repo, "120000", "link", "target");
        AddEntry(repo, "120000", "link", "other");
        var ui = new InlineUiDispatcher();
        using var tab = await TestTab.OpenAsync(repo, ui);
        tab.ShowWorkspace(changes: true);
        await tab.RefreshStatusAsync();

        var row = tab.StagedRows!.OfType<ChangeFileRow>().Single();
        tab.SelectChangeRows(isStaged: true, [row], row);
        await ui.WaitForObservedAsync();
        tab.SetWorkingDiffSelection(Enumerable.Range(0, tab.ChangesDiffLines!.Count).ToArray());

        Assert.True(tab.HasSelectedLines);
        Assert.False(tab.CanApplySelectedLines);
        Assert.Equal(PartialChangeOps.LinkLinesReason, tab.LineActionsBlockedReason);
        Assert.Null(tab.PartialActionsBlockedReason);
    });

    private static TempRepo NewRepo()
    {
        var repo = new TempRepo();
        // The same result on every system: the mode lives in the index only.
        repo.Run("config", "core.filemode", "false");
        repo.Run("config", "core.symlinks", "false");
        repo.Run("config", "core.autocrlf", "false");
        return repo;
    }

    private static void AddEntry(TempRepo repo, string mode, string path, string content)
    {
        repo.WriteFile(path, content);
        var id = repo.Run("hash-object", "-w", "--", path).StandardOutput.Trim();
        repo.Run("update-index", "--add", "--cacheinfo", mode + "," + id + "," + path);
    }

    private static void CommitEntry(TempRepo repo, string mode, string path, string content)
    {
        AddEntry(repo, mode, path, content);
        repo.Run("commit", "--quiet", "-m", "Base");
    }

    private static void CommitExecutable(TempRepo repo, string path, string content) =>
        CommitEntry(repo, "100755", path, content);

    private static async Task ApplyAsync(TempRepo repo, string path, bool unstage, string? line)
    {
        var shown = (await new DiffParser(repo.Runner).ReadWorkingDiffAsync(repo.RepoPath, path, staged: unstage)).Single();
        var group = line is null
            ? PatchBuilder.WholeHunk(shown, 0)
            : (0, new HashSet<int> { shown.Hunks[0].Lines.ToList().FindIndex(l => l.Kind != DiffLineKind.Context && l.Kind != DiffLineKind.HunkHeader && l.Text == line) });
        Assert.True(await new PartialChangeOps(repo.Runner).ApplyToIndexAsync(repo.RepoPath, shown, [group], unstage));
    }

    private static string Index(TempRepo repo, string path)
    {
        var entry = repo.Run("ls-files", "-s", "--", path).StandardOutput;
        return entry.Length == 0 ? "" : entry[..6] + " " + path + ": " + repo.Run("show", ":" + path).StandardOutput;
    }
}
