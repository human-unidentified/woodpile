using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class LineActionsGitTests
{
    private static readonly string BaseText = string.Join('\n', Enumerable.Range(1, 30).Select(i => $"line {i}")) + "\n";

    private static readonly int[] HunkLineNumbers = [2, 15, 28];

    [Fact]
    public async Task Crlf_StagesOnlySelectedLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "a\r\nb\r\nc\r\nd\r\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "a\r\nB\r\nc\r\nD\r\n");

        var diff = await ReadDiffAsync(repo);
        await StageAsync(repo, diff, "-b", "+B");

        Assert.Equal("a\r\nB\r\nc\r\nd\r\n", IndexContent(repo, "file.txt"));
        Assert.Equal("a\r\nB\r\nc\r\nD\r\n", WorktreeContent(repo, "file.txt"));
    }

    [Fact]
    public async Task NoNewlineAtEnd_StagesChangedLastLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "a\nb\nc");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "A\nb\nC");

        var diff = await ReadDiffAsync(repo);
        await StageAsync(repo, diff, "-c", "+C");

        Assert.Equal("a\nb\nC", IndexContent(repo, "file.txt"));
        Assert.Equal("A\nb\nC", WorktreeContent(repo, "file.txt"));
    }

    [Fact]
    public async Task NoNewlineAtEnd_StagesAddedLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "a\nb\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "a\nb\nc");

        var diff = await ReadDiffAsync(repo);
        await StageAsync(repo, diff, "+c");

        Assert.Equal("a\nb\nc", IndexContent(repo, "file.txt"));
    }

    [Fact]
    public async Task OnlyRemovedLines_StagesOnlySelectedLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "a\nb\nc\nd\ne\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "a\nc\ne\n");

        var diff = await ReadDiffAsync(repo);
        await StageAsync(repo, diff, "-d");

        Assert.Equal("a\nb\nc\ne\n", IndexContent(repo, "file.txt"));
    }

    [Fact]
    public async Task MixedHunk_OneSideOfReplacedPair_StagesOnlyThatSide()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "a\nb\nc\nd\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "a\nB\nC\nd\n");

        var diff = await ReadDiffAsync(repo);
        await StageAsync(repo, diff, "+B", "-c");

        Assert.Equal("a\nb\nB\nd\n", IndexContent(repo, "file.txt"));
    }

    [Fact]
    public async Task MixedHunk_UnstageOneSideOfReplacedPair()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "a\nb\nc\nd\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "a\nB\nC\nd\n");
        repo.Run("add", "file.txt");

        var diff = await ReadDiffAsync(repo, staged: true);
        await UnstageAsync(repo, diff, "-b", "+B");

        Assert.Equal("a\nb\nC\nd\n", IndexContent(repo, "file.txt"));
        Assert.Equal("a\nB\nC\nd\n", WorktreeContent(repo, "file.txt"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task SelectionInSeveralHunks_Stage(int hunkCount)
    {
        using var repo = new TempRepo();
        CommitBaseAndEdit(repo, hunkCount);

        var diff = await ReadDiffAsync(repo);
        Assert.Equal(hunkCount, diff.Hunks.Count);
        await StageAsync(repo, diff, Picks(hunkCount));

        Assert.Equal(ExpectedStaged(hunkCount), IndexContent(repo, "file.txt"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task SelectionInSeveralHunks_Unstage(int hunkCount)
    {
        using var repo = new TempRepo();
        CommitBaseAndEdit(repo, hunkCount);
        repo.Run("add", "file.txt");

        var diff = await ReadDiffAsync(repo, staged: true);
        Assert.Equal(hunkCount, diff.Hunks.Count);
        await UnstageAsync(repo, diff, Picks(hunkCount));

        var expected = ExpectedStaged(hunkCount);
        var all = EditedText(hunkCount);
        Assert.Equal(all, WorktreeContent(repo, "file.txt"));
        Assert.Equal(StagedAfterUnstage(hunkCount), IndexContent(repo, "file.txt"));
        Assert.NotEqual(expected, IndexContent(repo, "file.txt"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task SelectionInSeveralHunks_Discard(int hunkCount)
    {
        using var repo = new TempRepo();
        CommitBaseAndEdit(repo, hunkCount);

        var diff = await ReadDiffAsync(repo);
        await DiscardAsync(repo, diff, Picks(hunkCount));

        Assert.Equal(StagedAfterUnstage(hunkCount), WorktreeContent(repo, "file.txt"));
        Assert.Equal(BaseText, IndexContent(repo, "file.txt"));
    }

    [Fact]
    public async Task SelectionInThreeHunks_NeedsOneGitApply()
    {
        using var repo = new TempRepo();
        CommitBaseAndEdit(repo, 3);
        var log = new RecordingLog();
        var runner = new GitRunner(repo.Runner.ExecutablePath, log);
        var diff = await ReadDiffAsync(repo);
        var groups = Select(diff, ["-line 2", "+changed 2", "-line 15", "+changed 15", "-line 28", "+changed 28"]);

        var patch = PatchBuilder.Build(diff, groups);
        await new IndexOps(runner).ApplyPatchToIndexAsync(repo.RepoPath, patch, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(3, patch.Split("\n@@ ").Length - 1);
        Assert.Single(log.Entries, entry => entry.Arguments.Contains("apply"));
        Assert.Equal(EditedText(3), IndexContent(repo, "file.txt"));
    }

    [Fact]
    public async Task Stage_FailureInSecondHunk_ChangesNothing()
    {
        using var repo = new TempRepo();
        CommitBaseAndEdit(repo, 3);
        var diff = await ReadDiffAsync(repo);
        var groups = Select(diff, ["-line 2", "+changed 2", "-line 15", "+changed 15", "-line 28", "+changed 28"]);
        // The middle hunk no longer fits the index.
        var index = new IndexOps(repo.Runner);
        await index.ApplyPatchToIndexAsync(repo.RepoPath, PatchBuilder.BuildHunk(diff, 1), cancellationToken: TestContext.Current.CancellationToken);
        var indexBefore = IndexContent(repo, "file.txt");
        var worktreeBefore = WorktreeContent(repo, "file.txt");

        await Assert.ThrowsAsync<GitException>(() => ApplyToIndexAsync(repo, diff, groups, reverse: false));

        Assert.Equal(indexBefore, IndexContent(repo, "file.txt"));
        Assert.Equal(worktreeBefore, WorktreeContent(repo, "file.txt"));
    }

    [Fact]
    public async Task Discard_FailureInSecondHunk_ChangesNothing()
    {
        using var repo = new TempRepo();
        CommitBaseAndEdit(repo, 3);
        var diff = await ReadDiffAsync(repo);
        var groups = Select(diff, ["-line 2", "+changed 2", "-line 15", "+changed 15", "-line 28", "+changed 28"]);
        // The middle hunk no longer fits the file.
        repo.WriteFile("file.txt", Edit(BaseText, [0, 2]).Replace("line 15", "other 15", StringComparison.Ordinal));
        var worktreeBefore = WorktreeContent(repo, "file.txt");
        var indexBefore = IndexContent(repo, "file.txt");

        await Assert.ThrowsAsync<GitException>(() => DiscardGroupsAsync(repo, diff, groups));

        Assert.Equal(worktreeBefore, WorktreeContent(repo, "file.txt"));
        Assert.Equal(indexBefore, IndexContent(repo, "file.txt"));
    }

    [Fact]
    public async Task Crlf_UnstagesOnlySelectedLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "a\r\nb\r\nc\r\nd\r\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "a\r\nB\r\nc\r\nD\r\n");
        repo.Run("add", "file.txt");

        var diff = await ReadDiffAsync(repo, staged: true);
        await UnstageAsync(repo, diff, "-b", "+B");

        Assert.Equal("a\r\nb\r\nc\r\nD\r\n", IndexContent(repo, "file.txt"));
        Assert.Equal("a\r\nB\r\nc\r\nD\r\n", WorktreeContent(repo, "file.txt"));
    }

    [Fact]
    public async Task Crlf_DiscardsOnlySelectedLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "a\r\nb\r\nc\r\nd\r\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "a\r\nB\r\nc\r\nD\r\n");

        var diff = await ReadDiffAsync(repo);
        await DiscardAsync(repo, diff, "-b", "+B");

        Assert.Equal("a\r\nb\r\nc\r\nD\r\n", WorktreeContent(repo, "file.txt"));
        Assert.Equal("a\r\nb\r\nc\r\nd\r\n", IndexContent(repo, "file.txt"));
    }

    [Fact]
    public async Task NoNewlineAtEnd_StageOnlyAddedLineOfReplacedLastLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "a\nb");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "a\nc");

        var diff = await ReadDiffAsync(repo);
        await StageAsync(repo, diff, "+c");

        Assert.Equal("a\nb\nc", IndexContent(repo, "file.txt"));
        Assert.Equal("a\nc", WorktreeContent(repo, "file.txt"));
    }

    [Fact]
    public async Task NoNewlineAtEnd_UnstageOnlyRemovedLineOfReplacedLastLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "a\nb");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "a\nc");
        repo.Run("add", "file.txt");

        var diff = await ReadDiffAsync(repo, staged: true);
        await UnstageAsync(repo, diff, "-b");

        Assert.Equal("a\nb\nc", IndexContent(repo, "file.txt"));
        Assert.Equal("a\nc", WorktreeContent(repo, "file.txt"));
    }

    [Fact]
    public async Task NoNewlineAtEnd_DiscardOnlyRemovedLineOfReplacedLastLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "a\nb");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "a\nc");

        var diff = await ReadDiffAsync(repo);
        await DiscardAsync(repo, diff, "-b");

        Assert.Equal("a\nb\nc", WorktreeContent(repo, "file.txt"));
    }

    [Fact]
    public async Task NoNewlineAtEnd_UnstageAndDiscardLastLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "a\nb");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "A\nb\nc");
        repo.Run("add", "file.txt");

        var staged = await ReadDiffAsync(repo, staged: true);
        await UnstageAsync(repo, staged, "+c");
        Assert.Equal("A\nb\n", IndexContent(repo, "file.txt"));

        var unstaged = await ReadDiffAsync(repo);
        await DiscardAsync(repo, unstaged, "+c");
        Assert.Equal("A\nb\n", WorktreeContent(repo, "file.txt"));
    }

    [Fact]
    public async Task Discard_FirstHunkAddsLinesAndBlockRepeats_RestoresRightBlock()
    {
        using var repo = new TempRepo();
        var original = RepeatedBlockText(topLines: 0, firstValue: "ORIG");
        repo.WriteFile("file.txt", original);
        repo.Commit("Base");
        repo.WriteFile("file.txt", RepeatedBlockText(topLines: 10, firstValue: "CHG"));

        var diff = await ReadDiffAsync(repo);
        Assert.Equal(2, diff.Hunks.Count);
        await DiscardAsync(repo, diff, TopAndValuePicks());

        Assert.Equal(original, WorktreeContent(repo, "file.txt"));
    }

    [Fact]
    public async Task Unstage_FirstHunkAddsLinesAndBlockRepeats_RestoresRightBlock()
    {
        using var repo = new TempRepo();
        var original = RepeatedBlockText(topLines: 0, firstValue: "ORIG");
        repo.WriteFile("file.txt", original);
        repo.Commit("Base");
        var changed = RepeatedBlockText(topLines: 10, firstValue: "CHG");
        repo.WriteFile("file.txt", changed);
        repo.Run("add", "file.txt");

        var diff = await ReadDiffAsync(repo, staged: true);
        Assert.Equal(2, diff.Hunks.Count);
        await UnstageAsync(repo, diff, TopAndValuePicks());

        Assert.Equal(original, IndexContent(repo, "file.txt"));
        Assert.Equal(changed, WorktreeContent(repo, "file.txt"));
    }

    [Fact]
    public async Task Stage_FirstHunkAddsLinesAndBlockRepeats_StagesRightBlock()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", RepeatedBlockText(topLines: 0, firstValue: "ORIG"));
        repo.Commit("Base");
        var changed = RepeatedBlockText(topLines: 10, firstValue: "CHG");
        repo.WriteFile("file.txt", changed);

        var diff = await ReadDiffAsync(repo);
        await StageAsync(repo, diff, TopAndValuePicks());

        Assert.Equal(changed, IndexContent(repo, "file.txt"));
    }

    private static string[] TopAndValuePicks() =>
        [.. Enumerable.Range(1, 10).Select(i => $"+top {i}"), "-ORIG", "+CHG"];

    // Two blocks of seven lines. The second block always has the value CHG and is never changed.
    private static string RepeatedBlockText(int topLines, string firstValue)
    {
        var lines = Enumerable.Range(1, topLines).Select(i => $"top {i}").ToList();
        void Block(string value)
        {
            lines.AddRange(["x1", "x2", "x3", value, "x5", "x6", "x7"]);
        }

        lines.AddRange(Enumerable.Range(1, 19).Select(i => $"f {i}"));
        Block(firstValue);
        lines.AddRange(Enumerable.Range(20, 23).Select(i => $"f {i}"));
        Block("CHG");
        lines.AddRange(Enumerable.Range(43, 10).Select(i => $"f {i}"));
        return string.Join('\n', lines) + "\n";
    }

    [Fact]
    public async Task IntentToAddFile_StagesOnlySelectedLines()
    {
        using var repo = new TempRepo();
        repo.WriteFile("keep.txt", "keep\n");
        repo.Commit("Base");
        repo.WriteFile("new.txt", "one\ntwo\nthree\n");
        repo.Run("add", "-N", "new.txt");

        var diff = await ReadDiffAsync(repo);
        Assert.True(diff.IsNewFile);
        await StageAsync(repo, diff, "+one", "+three");

        Assert.Equal("one\nthree\n", IndexContent(repo, "new.txt"));
        Assert.Equal("one\ntwo\nthree\n", WorktreeContent(repo, "new.txt"));
    }

    [Fact]
    public async Task IntentToAddFile_DiscardsOnlySelectedLines()
    {
        using var repo = new TempRepo();
        repo.WriteFile("keep.txt", "keep\n");
        repo.Commit("Base");
        repo.WriteFile("new.txt", "one\ntwo\nthree\n");
        repo.Run("add", "-N", "new.txt");

        var diff = await ReadDiffAsync(repo);
        await DiscardAsync(repo, diff, "+two");

        Assert.Equal("one\nthree\n", WorktreeContent(repo, "new.txt"));
    }

    [Fact]
    public async Task StagedRename_UnstageSomeLines_KeepsRename()
    {
        using var repo = RenameRepo();

        var diff = await ReadDiffAsync(repo, staged: true);
        Assert.True(diff.IsRenamed);
        await UnstageAsync(repo, diff, "-line 28", "+changed two");

        AssertRenameKept(repo);
        Assert.Equal(RenamedIndexText(withOne: true, withTwo: false), IndexContent(repo, "new.txt"));
        Assert.Equal(RenamedIndexText(withOne: true, withTwo: true), WorktreeContent(repo, "new.txt"));
    }

    [Fact]
    public async Task StagedRename_UnstageHunk_KeepsRename()
    {
        using var repo = RenameRepo();

        var diff = await ReadDiffAsync(repo, staged: true);
        Assert.Equal(2, diff.Hunks.Count);
        var patch = PatchBuilder.BuildHunk(diff, 1, reverse: true);
        await new IndexOps(repo.Runner).ApplyPatchToIndexAsync(repo.RepoPath, patch, reverse: true, cancellationToken: TestContext.Current.CancellationToken);

        AssertRenameKept(repo);
        Assert.Equal(RenamedIndexText(withOne: true, withTwo: false), IndexContent(repo, "new.txt"));
    }

    [Fact]
    public async Task StagedRename_UnstageSelectedLinesOfBothHunks_KeepsRename()
    {
        using var repo = RenameRepo();

        var diff = await ReadDiffAsync(repo, staged: true);
        await UnstageAsync(repo, diff, "-line 2", "+changed one", "-line 28", "+changed two");

        AssertRenameKept(repo);
        Assert.Equal(RenamedIndexText(withOne: false, withTwo: false), IndexContent(repo, "new.txt"));
    }

    private sealed class RecordingLog : ICommandLog
    {
        public List<CommandLogEntry> Entries { get; } = [];

        public void Log(CommandLogEntry entry) => Entries.Add(entry);
    }

    private static TempRepo RenameRepo() =>
        SharedStart.Create(nameof(RenameRepo), repo =>
        {
            repo.WriteFile("old.txt", BaseText);
            repo.Commit("Base");
            repo.Run("mv", "old.txt", "new.txt");
            repo.WriteFile("new.txt", RenamedIndexText(withOne: true, withTwo: true));
            repo.Run("add", "-A");
        });

    private static string RenamedIndexText(bool withOne, bool withTwo)
    {
        var lines = BaseText.Split('\n').ToList();
        if (withOne)
        {
            lines[1] = "changed one";
        }

        if (withTwo)
        {
            lines[27] = "changed two";
        }

        return string.Join('\n', lines);
    }

    private static void AssertRenameKept(TempRepo repo)
    {
        var tracked = repo.Run("ls-files", "--stage").StandardOutput;
        Assert.Contains("new.txt", tracked);
        Assert.DoesNotContain("old.txt", tracked);
        var status = repo.Run("diff", "--cached", "--name-status", "-M").StandardOutput;
        Assert.StartsWith("R", status);
        Assert.Contains("old.txt", status);
        Assert.Contains("new.txt", status);
    }

    private static string EditedText(int hunkCount) => Edit(BaseText, Enumerable.Range(0, hunkCount));

    private static string Edit(string text, IEnumerable<int> hunks)
    {
        var lines = text.Split('\n').ToList();
        foreach (var hunk in hunks)
        {
            lines[HunkLineNumbers[hunk] - 1] = $"changed {HunkLineNumbers[hunk]}";
        }

        return string.Join('\n', lines);
    }

    private static void CommitBaseAndEdit(TempRepo repo, int hunkCount)
    {
        repo.WriteFile("file.txt", BaseText);
        repo.Commit("Base");
        repo.WriteFile("file.txt", EditedText(hunkCount));
    }

    // Select the changes of the first and the last hunk only.
    private static string[] Picks(int hunkCount) =>
    [
        $"-line {HunkLineNumbers[0]}",
        $"+changed {HunkLineNumbers[0]}",
        $"-line {HunkLineNumbers[hunkCount - 1]}",
        $"+changed {HunkLineNumbers[hunkCount - 1]}",
    ];

    private static string ExpectedStaged(int hunkCount) => Edit(BaseText, [0, hunkCount - 1]);

    private static string StagedAfterUnstage(int hunkCount) =>
        Edit(BaseText, Enumerable.Range(1, hunkCount - 2));

    private static string IndexContent(TempRepo repo, string path) => repo.Run("show", ":" + path).StandardOutput;

    private static string WorktreeContent(TempRepo repo, string path) => File.ReadAllText(Path.Combine(repo.RepoPath, path));

    private static async Task<DiffFile> ReadDiffAsync(TempRepo repo, bool staged = false) =>
        (await new DiffParser(repo.Runner).ReadWorkingDiffAsync(repo.RepoPath, staged: staged)).Single();

    private static IReadOnlyList<(int HunkIndex, IReadOnlySet<int> LineIndexes)> Select(DiffFile diff, string[] picks)
    {
        var (lines, map) = DiffSelectionMap.Flatten(diff);
        var selected = new List<int>();
        for (var i = 0; i < lines.Count; i++)
        {
            var marker = lines[i].Kind switch
            {
                DiffLineKind.Added => "+",
                DiffLineKind.Removed => "-",
                _ => null,
            };
            if (marker is not null && picks.Contains(marker + lines[i].Text.TrimEnd('\r')))
            {
                selected.Add(i);
            }
        }

        Assert.Equal(picks.Length, selected.Count);
        return DiffSelectionMap.ToHunkGroups(map, selected, diff);
    }

    private static Task StageAsync(TempRepo repo, DiffFile diff, params string[] picks) =>
        ApplyToIndexAsync(repo, diff, Select(diff, picks), reverse: false);

    private static Task UnstageAsync(TempRepo repo, DiffFile diff, params string[] picks) =>
        ApplyToIndexAsync(repo, diff, Select(diff, picks), reverse: true);

    private static async Task ApplyToIndexAsync(
        TempRepo repo,
        DiffFile diff,
        IReadOnlyList<(int HunkIndex, IReadOnlySet<int> LineIndexes)> groups,
        bool reverse)
    {
        var patch = PatchBuilder.Build(diff, groups, reverse);
        await new IndexOps(repo.Runner).ApplyPatchToIndexAsync(repo.RepoPath, patch, reverse);
    }

    private static Task DiscardAsync(TempRepo repo, DiffFile diff, params string[] picks) =>
        DiscardGroupsAsync(repo, diff, Select(diff, picks));

    private static async Task DiscardGroupsAsync(
        TempRepo repo,
        DiffFile diff,
        IReadOnlyList<(int HunkIndex, IReadOnlySet<int> LineIndexes)> groups)
    {
        var patch = PatchBuilder.Build(diff, groups, reverse: true);
        await new IndexOps(repo.Runner).ApplyPatchToWorktreeAsync(repo.RepoPath, patch, reverse: true);
    }
}
