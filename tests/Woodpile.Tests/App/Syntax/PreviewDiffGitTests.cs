using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App.Syntax;

/// <summary>The diffs that open in their own window: a stash, a compare and a change from blame.</summary>
[Trait("Category", "Integration")]
public sealed class PreviewDiffGitTests : IDisposable
{
    private const string Filler = "int f0;\nint f1;\nint f2;\nint f3;\nint f4;\nint f5;\nint f6;\nint f7;\n";

    // Line 1 opens a block comment or not. The changed line is far below, so its hunk does not show line 1.
    private const string Code = "int open;\n" + Filler + "int value = 1;\n// */\n";
    private const string Commented = "/*\n" + Filler + "int value = 2;\n*/\n";

    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new();
    private readonly MemoryCommandLog _log = new();
    private readonly SyntaxCounts _counts = new();
    private readonly SyntaxService _syntax;

    public PreviewDiffGitTests() => _syntax = new SyntaxService(_ui, _counts, _ => { });

    public void Dispose() => _repo.Dispose();

    // Only the color loader asks git for a batch check or a blob in these flows.
    private int GitCalls => _log.Entries.Count(entry => entry.Arguments.Contains("cat-file"));

    [Fact]
    public Task StashDiff_ColorsEachSide_AlsoForAnUntrackedFile_AndReadsItOnce() => UiThread.Run(async () =>
    {
        Commit("a.cs", Code);
        _repo.WriteFile("a.cs", Commented);
        _repo.WriteFile("new.cs", "// untracked\n");
        _repo.Run("stash", "push", "--include-untracked");
        using var tab = await OpenAsync();
        var files = await new StashOps(tab.Session.Runner).ReadDiffAsync(tab.RepoPath, "stash@{0}");

        var lines = tab.PreviewDiff(files, "No changes.");
        await LoadAsync(lines, last: 1);

        AssertComment(lines, DiffLineKind.Added, "int value = 2;", expected: true);
        AssertComment(lines, DiffLineKind.Removed, "int value = 1;", expected: false);
        AssertComment(lines, DiffLineKind.Added, "// untracked", expected: true);
        Assert.Equal(3, _counts.Parses);
        var calls = GitCalls;

        var again = tab.PreviewDiff(files, "No changes.");
        await LoadAsync(again, last: 1);

        AssertComment(again, DiffLineKind.Added, "int value = 2;", expected: true);
        Assert.Equal((calls, 3), (GitCalls, _counts.Parses));
    });

    [Fact]
    public Task Compare_TakesTheOldSideFromTheCommitThatGitCompares() => UiThread.Run(async () =>
    {
        Commit("a.cs", Code);
        _repo.Run("switch", "-c", "feature");
        Commit("a.cs", Commented);
        _repo.Run("switch", "main");
        Commit("a.cs", "/*\n" + Filler + "int value = 1;\n*/\n");
        using var tab = await OpenAsync();

        // Three dots, as "Compare with" does: the old side is the merge base, not the tip of main.
        var threeDot = tab.PreviewDiff(
            await new WorktreeOps(tab.Session.Runner).ReadBranchDiffAsync(tab.RepoPath, "main", "feature"),
            "No differences.");
        await LoadAsync(threeDot, last: 0);

        AssertComment(threeDot, DiffLineKind.Removed, "int value = 1;", expected: false);
        AssertComment(threeDot, DiffLineKind.Added, "int value = 2;", expected: true);

        // Two dots, as the compare of two commits does: the old side is the tip of main.
        var twoDot = tab.PreviewDiff(
            await tab.Session.ReadComparisonDiffAsync("main", "feature", "a.cs", oldPath: null, cancellationToken: CancellationToken.None),
            "No differences.");
        await LoadAsync(twoDot, last: 0);

        AssertComment(twoDot, DiffLineKind.Removed, "int value = 1;", expected: true);
        AssertComment(twoDot, DiffLineKind.Added, "int value = 2;", expected: true);
    });

    [Fact]
    public Task BlameChange_GetsColors() => UiThread.Run(async () =>
    {
        Commit("a.cs", Code);
        Commit("a.cs", Commented);
        using var tab = await OpenAsync();
        var sha = _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var commit = new BlameCommit(sha, "Test", "test@example.com", DateTimeOffset.UnixEpoch, "Change", IsBoundary: false, null, null, "a.cs");

        var lines = await tab.Blame.ReadChangeAsync(commit);
        await LoadAsync(lines, last: 0);

        AssertComment(lines, DiffLineKind.Added, "int value = 2;", expected: true);
        AssertComment(lines, DiffLineKind.Removed, "int value = 1;", expected: false);
    });

    private Task<RepoTabViewModel> OpenAsync() =>
        TestTab.OpenAsync(_repo, _ui, _syntax, new GitRunner(_repo.Runner.ExecutablePath, _log));

    private void Commit(string path, string content)
    {
        _repo.WriteFile(path, content);
        _repo.Commit("Change");
    }

    // Does what the diff view does: it shows the files, and the delay ends.
    private async Task LoadAsync(IReadOnlyList<DiffLine> lines, int last)
    {
        Assert.IsType<SyntaxDiffLines>(lines).Syntax.Show(0, last);
        var timer = _ui.Timers.Last(timer => timer.Interval == SyntaxService.Delay);
        if (timer.IsEnabled)
        {
            timer.Tick();
        }

        await _ui.WaitForObservedAsync();
    }

    // A line in a comment has the comment color on its first word.
    private static void AssertComment(IReadOnlyList<DiffLine> lines, DiffLineKind kind, string text, bool expected)
    {
        var diff = Assert.IsType<SyntaxDiffLines>(lines);
        var row = diff.Single(line => line.Kind == kind && line.Text == text);
        var file = Math.Max(0, diff.TakeWhile(line => line != row).Count(line => line.Kind == DiffLineKind.FileHeader) - 1);
        var colors = diff.Syntax.ColorsOf(file);
        var oldSide = kind == DiffLineKind.Removed;
        var word = text.StartsWith("//", StringComparison.Ordinal) ? "untracked" : "int";

        var color = SyntaxColorAt.Light(oldSide ? colors?.Old : colors?.New, row, oldSide ? row.OldNo : row.NewNo, word);

        Assert.Equal(expected, SyntaxColorAt.Comment.Equals(color));
    }
}
