using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class DisabledActionRulesTests
{
    [Fact]
    public void DeleteBranch_IsBlockedOnlyForTheCurrentBranch()
    {
        Assert.NotNull(DisabledActionRules.DeleteBranchBlockedReason(true));
        Assert.Null(DisabledActionRules.DeleteBranchBlockedReason(false));
    }

    [Fact]
    public void Discard_IsBlockedWhenAFileIsStaged()
    {
        Assert.Contains("Unstage", DisabledActionRules.DiscardBlockedReason(true));
        Assert.Null(DisabledActionRules.DiscardBlockedReason(false));
        Assert.StartsWith("This file", DisabledActionRules.DiscardBlockedReason(true, singleFile: true));
    }

    [Fact]
    public void Rewrite_IsBlockedDuringMergeOrRebase()
    {
        Assert.Contains("merge/rebase", DisabledActionRules.RewriteBlockedReason(true));
        Assert.Null(DisabledActionRules.RewriteBlockedReason(false));
    }
}
