using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;

namespace Woodpile.Tests.App;

public sealed class ResetQuestionTests
{
    [Theory]
    [InlineData(false, "A backup ref is created first.")]
    [InlineData(true, "A backup ref is created first. The branch is already pushed. You will need a force push.")]
    [InlineData(null, "A backup ref is created first. Woodpile could not check if the branch is on a remote. If it is, you will need a force push.")]
    public void NothingToLose_HasNoList(bool? onRemote, string detail)
    {
        var question = ResetQuestion.Hard("abc1234", [], new ResetScan([], null), "Trash", onRemote);

        Assert.Equal("Reset current branch and discard changes to abc1234?", question.Question);
        Assert.Equal(detail, question.Detail);
        Assert.Null(question.Items);
    }

    [Fact]
    public void SeveralUntrackedFiles_AreCountedAndNamed()
    {
        var question = ResetQuestion.Hard("abc1234", [], new ResetScan(["build/", "new.txt"], null), "Trash", onRemote: false);

        Assert.Equal(["build/ (untracked)", "new.txt (untracked)"], question.Items);
        Assert.Equal(
            "Files that will be lost are listed below. 2 of them are untracked, so git has no copy. Woodpile moves them to the Trash first. A backup ref is created first.",
            question.Detail);
    }

    [Fact]
    public void UnknownSparseCheckout_DoesNotSayThatTheFilesWillBeLost() =>
        Assert.StartsWith(
            "Files that can be lost are listed below. 1 of them is untracked",
            ResetQuestion.Hard("abc1234", [], new ResetScan(["new.txt"], null, MayKeepSome: true), "Trash", onRemote: false).Detail);

    [Fact]
    public void Move_KeepsTheChangesNote() =>
        Assert.Equal(
            "Changes stay staged. A backup ref is created first.",
            ResetQuestion.Move("main", "abc1234", "Changes stay staged.", onRemote: false).Detail);
}
