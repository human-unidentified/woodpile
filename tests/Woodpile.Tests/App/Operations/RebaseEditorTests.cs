using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class RebaseEditorTests
{
    [Fact]
    public void NewEditor_HasNoChanges()
    {
        var editor = Create(3);

        Assert.False(editor.HasChanges);
        Assert.Equal("No changes", editor.Summary);
        Assert.Null(editor.Error);
        Assert.Equal(["c1 Pick", "c2 Pick", "c3 Pick"], Steps(editor));
        Assert.Equal("base", editor.ToPlan().BaseSha);
    }

    [Fact]
    public void Move_ChangesOrderAndCountsOnlyTheMovedCommit()
    {
        var editor = Create(4);

        editor.Move(0, 1);
        editor.Move(1, 1);

        Assert.Equal(["c1 Pick", "c4 Pick", "c2 Pick", "c3 Pick"], Steps(editor));
        Assert.Equal("1 moved", editor.Summary);
        Assert.False(editor.CanMove(0, -1));
        Assert.False(editor.CanMove(3, 1));
    }

    [Fact]
    public void SquashTwice_MakesOneGroupWithAllMessages()
    {
        var editor = Create(3);

        editor.Squash(0);
        editor.Squash(0);

        var row = Assert.Single(editor.Rows);
        Assert.Equal("Commit 1\n\nCommit 2\n\nCommit 3", row.Message);
        Assert.Equal(["c1 Pick", "c2 Fixup", "c3 Fixup Commit 1\n\nCommit 2\n\nCommit 3"], Steps(editor));
        Assert.Equal("2 squashed", editor.Summary);
        Assert.True(editor.IsOneDiff(row));
    }

    [Fact]
    public void Squash_CommitsThatWereNotTogether_HaveNoCommonDiff()
    {
        var editor = Create(3);

        editor.Move(0, 1);
        editor.Squash(1);

        Assert.Equal(["c1", "c3"], editor.Rows[1].Commits.Select(commit => commit.Sha));
        Assert.False(editor.IsOneDiff(editor.Rows[1]));
    }

    [Fact]
    public void SquashBlockedReason_ForOldestAndDeleted()
    {
        var editor = Create(3);
        editor.ToggleDeleted(1);

        Assert.Contains("previous commit is deleted", editor.SquashBlockedReason(0));
        Assert.Contains("is deleted", editor.SquashBlockedReason(1));
        Assert.Contains("oldest", editor.SquashBlockedReason(2));
    }

    [Fact]
    public void Delete_GroupAndRestore()
    {
        var editor = Create(3);
        editor.Squash(0);

        editor.ToggleDeleted(0);
        Assert.Equal(["c1 Pick", "c2 Drop", "c3 Drop"], Steps(editor));
        Assert.Equal("2 deleted", editor.Summary);
        Assert.Equal(["c3", "c2"], editor.DeletedCommits.Select(commit => commit.Sha));

        editor.ToggleDeleted(0);
        Assert.Equal("1 squashed", editor.Summary);
    }

    [Fact]
    public void DeleteAll_IsAnError()
    {
        var editor = Create(2);
        editor.ToggleDeleted(0);
        editor.ToggleDeleted(1);

        Assert.Equal("Keep at least one commit.", editor.Error);
    }

    [Fact]
    public void SetMessage_SameTextIsNoChange()
    {
        var editor = Create(2);

        editor.SetMessage(0, "Commit 2\r\n");
        Assert.False(editor.HasChanges);

        editor.SetMessage(0, "New\r\n\r\n#1 body\n");
        Assert.Equal("1 reworded", editor.Summary);
        Assert.Equal(["c1 Pick", "c2 Pick New\n\n#1 body"], Steps(editor));

        editor.Reset();
        Assert.False(editor.HasChanges);
    }

    [Fact]
    public void TakeOut_NewestAfterSquash_RestoresThePlan()
    {
        var editor = Create(3);
        editor.Squash(0);

        Assert.Equal(0, editor.TakeOut(0, "c3"));
        Assert.False(editor.HasChanges);
    }

    [Fact]
    public void TakeOut_Oldest_GoesBelowTheGroup()
    {
        var editor = Create(3);
        editor.Squash(0);
        editor.Squash(0);

        Assert.Equal(1, editor.TakeOut(0, "c1"));
        Assert.Equal(["c1 Pick", "c2 Pick", "c3 Fixup Commit 2\n\nCommit 3"], Steps(editor));
    }

    [Fact]
    public void TakeOut_FromThree_RebuildsTheMessage()
    {
        var editor = Create(3);
        editor.Squash(0);
        editor.Squash(0);

        editor.TakeOut(0, "c2");

        Assert.Equal("Commit 1\n\nCommit 3", editor.Rows[1].Message);
    }

    [Fact]
    public void TakeOut_KeepsTheTextOfTheUser()
    {
        var editor = Create(3);
        editor.Squash(0);
        editor.Squash(0);
        editor.SetMessage(0, "Mine");

        editor.TakeOut(0, "c3");

        Assert.Equal("Mine", editor.Rows[1].Message);
        Assert.Equal("Commit 3", editor.Rows[0].Message);
    }

    [Fact]
    public void TakeOut_RewordedCommit_KeepsItsNewMessage()
    {
        var editor = Create(2);
        editor.SetMessage(0, "New");
        editor.Squash(0);

        editor.TakeOut(0, "c2");

        Assert.Equal(["c1 Pick", "c2 Pick New"], Steps(editor));
    }

    [Fact]
    public void Ungroup_DeletedGroup_KeepsTheCommitsDeleted()
    {
        var editor = Create(3);
        editor.Squash(0);
        editor.ToggleDeleted(0);

        editor.Ungroup(0);

        Assert.Equal(["c1 Pick", "c2 Drop", "c3 Drop"], Steps(editor));
    }

    public static TheoryData<string> Changes => ["Move", "Squash", "Delete", "Message", "Reset", "TakeOut", "Ungroup"];

    [Theory]
    [MemberData(nameof(Changes))]
    public void Undo_GoesBackOneStep(string change)
    {
        var editor = Create(4);
        editor.Squash(0);
        var before = Steps(editor);
        Action act = change switch
        {
            "Move" => () => editor.Move(0, 1),
            "Squash" => () => editor.Squash(0),
            "Delete" => () => editor.ToggleDeleted(0),
            "Message" => () => editor.SetMessage(1, "New"),
            "Reset" => editor.Reset,
            "TakeOut" => () => editor.TakeOut(0, "c4"),
            _ => () => editor.Ungroup(0),
        };

        act();
        Assert.NotEqual(before, Steps(editor));
        editor.Undo();

        Assert.Equal(before, Steps(editor));
        editor.Undo();
        Assert.False(editor.HasChanges);
        Assert.False(editor.CanUndo);
    }

    private static string[] Steps(RebaseEditor editor) =>
        editor.ToPlan().Steps.Select(step => $"{step.Sha} {step.Action} {step.Message}".TrimEnd()).ToArray();

    private static RebaseEditor Create(int count) => new(new RebaseRange(
        "base",
        Enumerable.Range(1, count).Reverse()
            .Select(number => new RebaseCommit(
                $"c{number}", [number == 1 ? "base" : $"c{number - 1}"], "Ann", DateTimeOffset.UnixEpoch, $"Commit {number}"))
            .ToList()));
}
