using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.Tests.App;

public sealed class ResetQuestionTests
{
    [Theory]
    [InlineData(false, "A backup ref keeps the current commit.")]
    [InlineData(true, "A backup ref keeps the current commit. The branch is already pushed. You will need a force push.")]
    [InlineData(null, "A backup ref keeps the current commit. Woodpile could not check if the branch is on a remote. If it is, you will need a force push.")]
    public void NothingToLose_HasNoList(bool? onRemote, string detail)
    {
        var question = ResetQuestion.Hard("abc1234", [], new ResetScan([], null), "Trash", onRemote);

        Assert.Equal("Reset the current branch to abc1234 and discard local changes?", question.Question);
        Assert.Equal(detail, question.Detail);
        Assert.Null(question.Items);
    }

    [Theory]
    [InlineData(1, "", "Your edits in the file below will be lost for ever. ")]
    [InlineData(2, "", "Your edits in the files below will be lost for ever. ")]
    [InlineData(0, "new.txt", "This file is not in git, so Woodpile moves it to the Recycle Bin before the reset. ")]
    [InlineData(0, "new.txt|other.txt", "These files are not in git, so Woodpile moves them to the Recycle Bin before the reset. ")]
    [InlineData(0, "build/", "This folder is not in git, so Woodpile moves it to the Recycle Bin before the reset. ")]
    [InlineData(0, "build/|out/", "These folders are not in git, so Woodpile moves them to the Recycle Bin before the reset. ")]
    [InlineData(0, "build/|new.txt", "These items are not in git, so Woodpile moves them to the Recycle Bin before the reset. ")]
    [InlineData(1, "new.txt", "1 of the files below is not in git, so Woodpile moves it to the Recycle Bin before the reset. Your edits in the other file will be lost for ever. ")]
    [InlineData(2, "new.txt|other.txt", "2 of the files below are not in git, so Woodpile moves them to the Recycle Bin before the reset. Your edits in the other files will be lost for ever. ")]
    [InlineData(1, "build/", "1 of the items below is not in git, so Woodpile moves it to the Recycle Bin before the reset. Your edits in the other file will be lost for ever. ")]
    public void Detail_SaysWhatIsLostAndWhatGoesToTheBin(int tracked, string untracked, string loss) =>
        Assert.Equal(loss + "A backup ref keeps the current commit.", Hard(tracked, untracked).Detail);

    [Theory]
    [InlineData(0, "new.txt", "This file is not in git. The reset can overwrite it, so Woodpile moves it to the Recycle Bin first. ")]
    [InlineData(0, "new.txt|other.txt", "These files are not in git. The reset can overwrite them, so Woodpile moves them to the Recycle Bin first. ")]
    [InlineData(2, "new.txt", "1 of the files below is not in git. The reset can overwrite it, so Woodpile moves it to the Recycle Bin first. Your edits in the other files will be lost for ever. ")]
    public void UnknownSparseCheckout_SaysThatTheResetCanOverwrite(int tracked, string untracked, string loss) =>
        Assert.Equal(loss + "A backup ref keeps the current commit.", Hard(tracked, untracked, mayKeepSome: true).Detail);

    [Fact]
    public void UntrackedFiles_AreNamedBeforeTheTrackedOnes() =>
        Assert.Equal(["build/ (untracked)", "new.txt (untracked)", "file1.txt"], Hard(1, "build/|new.txt").Items);

    [Fact]
    public void Move_KeepsTheChangesNote() =>
        Assert.Equal(
            "Changes stay staged. A backup ref is created first.",
            ResetQuestion.Move("main", "abc1234", "Changes stay staged.", onRemote: false).Detail);

    private static ResetQuestion Hard(int tracked, string untracked, bool mayKeepSome = false) =>
        ResetQuestion.Hard(
            "abc1234",
            Enumerable.Range(1, tracked).Select(number => new FileChange($"file{number}.txt", null, FileChangeStatus.Modified, IsStaged: false)).ToList(),
            new ResetScan(untracked.Split('|', StringSplitOptions.RemoveEmptyEntries), null, mayKeepSome),
            "Recycle Bin",
            onRemote: false);
}
