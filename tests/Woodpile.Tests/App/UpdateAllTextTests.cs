using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;

namespace Woodpile.Tests.App;

public sealed class UpdateAllTextTests
{
    private const string OldSha = "1111111111111111111111111111111111111111";
    private const string NewSha = "2222222222222222222222222222222222222222";

    [Fact]
    public void Report_HasALineForEachBranchThatMovedOrNeedsTheUser()
    {
        BranchUpdateResult[] results =
        [
            new(Step("main", BranchUpdateKind.FastForward), BranchUpdateOutcome.Updated),
            new(Step("feat/sync", BranchUpdateKind.UpstreamRebased), BranchUpdateOutcome.Rebased),
            new(Step("feat/tags", BranchUpdateKind.FastForward), BranchUpdateOutcome.Skipped, "checked out in worktree /work/tags"),
            new(Step("fix/a", BranchUpdateKind.Diverged) with { OwnCommits = 2 }, BranchUpdateOutcome.Skipped, "the branch has own commits"),
            new(Step("fix/b", BranchUpdateKind.FastForward), BranchUpdateOutcome.Failed, "the branch changed after the check"),
            new(Step("same", BranchUpdateKind.UpToDate), BranchUpdateOutcome.Unchanged),
            new(Step("local", BranchUpdateKind.NoUpstream), BranchUpdateOutcome.Unchanged),
            new(Step("mine", BranchUpdateKind.Ahead), BranchUpdateOutcome.Unchanged),
        ];

        Assert.Equal(
            """
            main       updated, fast-forward to origin/main
            feat/sync  upstream was rebased, reset to origin/feat/sync
            feat/tags  skipped, checked out in worktree /work/tags
            fix/a      diverged, 2 own commits, update it manually
            fix/b      failed, the branch changed after the check
            1 updated, 1 rebased, 1 up to date, 2 skipped, 1 failed, 1 ahead, 1 with no upstream
            To undo a reset, open Actions > Backups…

            """.ReplaceLineEndings("\n"),
            UpdateAllText.Report(results));
    }

    [Fact]
    public void Report_NamesASubmoduleProblem()
    {
        var report = UpdateAllText.Report(
            [new(Step("main", BranchUpdateKind.FastForward), BranchUpdateOutcome.Updated, NeedsAttention: true, SubmoduleProblem: "stopped")]);

        Assert.StartsWith("main  updated, fast-forward to origin/main. Some submodules were not updated: stopped\n", report);
    }

    [Fact]
    public void Question_ShowsTheCurrentBranchFirst()
    {
        var question = UpdateAllText.CreateQuestion(
            "/work/repo",
            [
                Step("a", BranchUpdateKind.UpstreamRebased),
                Step("b", BranchUpdateKind.FastForward),
                Step("main", BranchUpdateKind.UpstreamRebased) with { IsCurrent = true },
                Step("skipped", BranchUpdateKind.UpstreamRebased) with { Skip = new BranchUpdateSkip("no", NeedsAttention: true) },
            ]);

        Assert.NotNull(question);
        Assert.True(question.Dangerous);
        Assert.Equal("Reset 2 branches to their rebased upstreams?", question.Question);
        Assert.StartsWith("Woodpile runs git reset --hard on the current branch main in /work/repo. ", question.Detail);
        Assert.Equal(["main (current): 1111111 to 2222222", "a: 1111111 to 2222222"], question.Items);
    }

    [Fact]
    public void FastForwards_NeedNoQuestion() =>
        Assert.Null(UpdateAllText.CreateQuestion("/work/repo", [Step("main", BranchUpdateKind.FastForward) with { IsCurrent = true }]));

    private static BranchUpdateStep Step(string branch, BranchUpdateKind kind) => new(branch, $"origin/{branch}", OldSha, NewSha, kind);
}
