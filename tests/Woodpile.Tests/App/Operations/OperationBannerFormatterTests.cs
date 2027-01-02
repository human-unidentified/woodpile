using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class OperationBannerFormatterTests
{
    [Fact]
    public void Title_Merge_NamesBothBranches()
    {
        var title = OperationBannerFormatter.Title(RepoState.Merging, new OperationInfo("feature/tag-filter", null, 0, 0), "main");

        Assert.Equal("Merging feature/tag-filter into main", title.Text);
    }

    [Fact]
    public void Title_MergeWithoutKnownSource_IsOneWord()
    {
        Assert.Equal("Merging", OperationBannerFormatter.Title(RepoState.Merging, null, "main").Text);
    }

    [Fact]
    public void Title_Rebase_NamesBranchAndBase()
    {
        var title = OperationBannerFormatter.Title(RepoState.Rebasing, new OperationInfo("feature/sync", "main", 3, 7), "feature/sync");

        Assert.Equal("Rebasing feature/sync onto main", title.Text);
    }

    [Fact]
    public void Title_DetachedRebase_SaysDetachedHead()
    {
        var title = OperationBannerFormatter.Title(RepoState.Rebasing, new OperationInfo(null, "1a2b3c4", 1, 2), null);

        Assert.Equal("Rebasing detached HEAD onto 1a2b3c4", title.Text);
    }

    [Theory]
    [InlineData(RepoState.CherryPicking, "Cherry-picking 1a2b3c4")]
    [InlineData(RepoState.Reverting, "Reverting 1a2b3c4")]
    public void Title_CherryPickAndRevert_NameTheCommit(RepoState state, string expected)
    {
        Assert.Equal(expected, OperationBannerFormatter.Title(state, new OperationInfo("1a2b3c4", null, 0, 0), "main").Text);
    }

    [Theory]
    [InlineData(2, 3, "2 of 3 conflicts left")]
    [InlineData(1, 2, "1 of 2 conflicts left")]
    [InlineData(1, 1, "1 conflict left")]
    [InlineData(3, 3, "3 conflicts left")]
    [InlineData(0, 3, "All conflicts resolved")]
    [InlineData(0, 0, "No conflicts")]
    public void CountText_Merge_ShowsConflictsLeft(int remaining, int total, string expected)
    {
        Assert.Equal(expected, OperationBannerFormatter.CountText(RepoState.Merging, null, remaining, total));
    }

    [Fact]
    public void Bisect_NamesTheOperationAndTheWayOut()
    {
        Assert.Equal("Bisecting", OperationBannerFormatter.Title(RepoState.Bisecting, null, "main").Text);
        Assert.Equal("To finish, run git bisect reset in a terminal", OperationBannerFormatter.CountText(RepoState.Bisecting, null, 0, 0));
    }

    [Theory]
    [InlineData(RepoState.Merging, true)]
    [InlineData(RepoState.Rebasing, true)]
    [InlineData(RepoState.CherryPicking, true)]
    [InlineData(RepoState.Reverting, true)]
    [InlineData(RepoState.Bisecting, false)]
    [InlineData(RepoState.Clean, false)]
    public void CanFinish_OnlyWithAnAbortCommand(RepoState state, bool expected)
    {
        Assert.Equal(expected, OperationBannerFormatter.CanFinish(state));
    }

    [Fact]
    public void SessionKey_CherryPickOfAnotherCommit_StartsANewSession()
    {
        var first = OperationBannerFormatter.SessionKey(RepoState.CherryPicking, new OperationInfo("1a2b3c4", null, 0, 0));
        var second = OperationBannerFormatter.SessionKey(RepoState.CherryPicking, new OperationInfo("5d6e7f8", null, 0, 0));

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void CountText_Rebase_StartsWithTheStep()
    {
        var text = OperationBannerFormatter.CountText(RepoState.Rebasing, new OperationInfo("f", "main", 3, 7), 1, 1);

        Assert.Equal("step 3 of 7 \u00B7 1 conflict left", text);
    }

    [Theory]
    [InlineData(2, "Resolve 2 conflicts first")]
    [InlineData(1, "Resolve 1 conflict first")]
    public void ContinueTooltip_WithConflicts_SaysWhatToDoFirst(int remaining, string expected)
    {
        Assert.Equal(expected, OperationBannerFormatter.ContinueTooltip("merge", remaining));
    }

    private const string GenericLoss = "All edits in the conflicted files and all staged changes are lost.";
    private const string RebaseLoss = "Resolved conflicts and all uncommitted changes in tracked files are lost.";
    private const string AmLoss = "The patches that are already applied are removed from the branch. All edits in the conflicted files and all staged changes are lost. If you committed since git am stopped, Git only ends the am and changes nothing.";

    [Theory]
    [InlineData(RepoState.Clean, GenericLoss)]
    [InlineData(RepoState.Merging, GenericLoss)]
    [InlineData(RepoState.Rebasing, RebaseLoss)]
    [InlineData(RepoState.ApplyingPatches, AmLoss)]
    [InlineData(RepoState.CherryPicking, GenericLoss)]
    [InlineData(RepoState.Reverting, GenericLoss)]
    [InlineData(RepoState.Bisecting, GenericLoss)]
    public void AbortLoss_NamesTheLostWorkOfTheOperation(RepoState state, string expected)
    {
        Assert.Equal(expected, OperationBannerFormatter.AbortLoss(state));
    }

    [Theory]
    [InlineData(RepoState.Clean, GenericLoss)]
    [InlineData(RepoState.Merging, GenericLoss)]
    [InlineData(RepoState.Rebasing, RebaseLoss)]
    [InlineData(RepoState.ApplyingPatches, GenericLoss)]
    [InlineData(RepoState.CherryPicking, GenericLoss)]
    [InlineData(RepoState.Reverting, GenericLoss)]
    [InlineData(RepoState.Bisecting, GenericLoss)]
    public void SkipLoss_WarnsAboutTrackedChangesOnlyForRebase(RepoState state, string expected)
    {
        Assert.Equal(expected, OperationBannerFormatter.SkipLoss(state));
    }

    [Fact]
    public void Am_ShowsTheBranchAndThePatchNumber()
    {
        var info = new OperationInfo(null, null, 1, 2);

        Assert.Equal("Applying patches to main", OperationBannerFormatter.Title(RepoState.ApplyingPatches, info, "main").Text);
        Assert.StartsWith("step 1 of 2", OperationBannerFormatter.CountText(RepoState.ApplyingPatches, info, 0, 0));
    }

    [Fact]
    public void SideLabels_Rebase_OursIsTheUpstream()
    {
        var labels = OperationBannerFormatter.SideLabels(RepoState.Rebasing, new OperationInfo("feature/sync", "main", 1, 1), "feature/sync");

        Assert.Equal(new ConflictSideLabels("main (upstream)", "feature/sync commit"), labels);
    }

    [Fact]
    public void SideLabels_Merge_UsesCurrentAndMergedBranch()
    {
        var labels = OperationBannerFormatter.SideLabels(RepoState.Merging, new OperationInfo("feature", null, 0, 0), "main");

        Assert.Equal(new ConflictSideLabels("main", "feature"), labels);
    }

    [Theory]
    [InlineData("src/notes/NoteSearch.cs", "src/notes/", "NoteSearch.cs")]
    [InlineData("f.txt", "", "f.txt")]
    public void ConflictFileItem_SplitsFolderAndName(string path, string directory, string name)
    {
        var item = new ConflictFileItem(path);

        Assert.Equal(directory, item.Directory);
        Assert.Equal(name, item.FileName);
    }
}
