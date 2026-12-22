using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class DisabledActionRulesTests
{
    [Theory]
    [InlineData(BackupKind.Branch, "feature/a", true)]
    [InlineData(BackupKind.Branch, "gone", false)]
    [InlineData(BackupKind.Head, "feature/a", false)]
    public void RestoreBackup_IsBlockedOnlyWhenTheDeletedBranchNameIsTaken(BackupKind kind, string name, bool blocked)
    {
        var backup = new RewriteBackup("refs/woodpile/backup/x", "0123456789abcdef", DateTimeOffset.Now, name, "subject", kind);

        var reason = DisabledActionRules.RestoreBackupBlockedReason(backup, ["main", "feature/a"]);

        Assert.Equal(blocked, reason is not null);
    }

    [Fact]
    public void PartialChange_IsBlockedOnlyForAFileWithDecodingErrors()
    {
        Assert.Contains("not UTF-8", DisabledActionRules.PartialChangeBlockedReason(true));
        Assert.Null(DisabledActionRules.PartialChangeBlockedReason(false));
    }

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
