using Woodpile.Core.Model;

namespace Woodpile.Core.Tests.Model;

public sealed class BlameModelTests
{
    private static readonly BlameCommit Ann = Commit("a1", "Ann");
    private static readonly BlameCommit Bob = Commit("b2", "Bob");

    [Fact]
    public void NewModel_AllLinesArePendingInOneGroup()
    {
        var model = new BlameModel(5);

        var group = Assert.Single(model.Groups);
        Assert.Equal(new BlameGroup(0, 5, -1), group);
        Assert.True(group.IsPending);
        Assert.Equal(0, model.AnnotatedLineCount);
        Assert.Null(model.CommitAt(2));
    }

    [Fact]
    public void Apply_SplitsPendingRunAndMergesNeighbourEntriesOfOneCommit()
    {
        var model = new BlameModel(6);

        model.Apply([Entry(Ann, final: 1, count: 2), Entry(Bob, final: 6, count: 1), Entry(Ann, final: 3, count: 1)]);

        Assert.Equal(
            [new BlameGroup(0, 3, 0), new BlameGroup(3, 2, -1), new BlameGroup(5, 1, 1)],
            model.Groups);
        Assert.Equal(4, model.AnnotatedLineCount);
        Assert.Equal([Ann, Bob], model.Commits);
        Assert.Same(Bob, model.CommitAt(5));
    }

    [Fact]
    public void Apply_KeepsSourceLinePerLine()
    {
        var model = new BlameModel(4);

        model.Apply([new BlameEntry(Ann, SourceLine: 10, FinalLine: 2, LineCount: 3)]);

        Assert.Equal([0, 10, 11, 12], Enumerable.Range(0, 4).Select(model.SourceLineAt));
    }

    [Fact]
    public void Apply_IgnoresLinesOutsideTheFile()
    {
        var model = new BlameModel(3);

        model.Apply([Entry(Ann, final: 3, count: 5), Entry(Bob, final: 9, count: 1)]);

        Assert.Equal(1, model.AnnotatedLineCount);
        Assert.Equal(new BlameGroup(2, 1, 0), model.Groups[^1]);
    }

    [Fact]
    public void Apply_RaisesChangedOnlyWhenLinesChange()
    {
        var model = new BlameModel(3);
        var raised = 0;
        model.Changed += (_, _) => raised++;

        model.Apply([]);
        model.Apply([Entry(Ann, final: 9, count: 1)]);
        model.Apply([Entry(Ann, final: 1, count: 1)]);

        Assert.Equal(1, raised);
    }

    [Fact]
    public void Apply_SameLineTwice_CountsItOnce()
    {
        var model = new BlameModel(2);

        model.Apply([Entry(Ann, final: 1, count: 1), Entry(Bob, final: 1, count: 1)]);

        Assert.Equal(1, model.AnnotatedLineCount);
        Assert.Same(Bob, model.CommitAt(0));
    }

    [Fact]
    public void GroupIndexOfLine_FindsGroupAndRejectsOutsideLines()
    {
        var model = new BlameModel(6);
        model.Apply([Entry(Ann, final: 1, count: 2), Entry(Bob, final: 3, count: 4)]);

        Assert.Equal([0, 0, 1, 1, 1, 1], Enumerable.Range(0, 6).Select(model.GroupIndexOfLine));
        Assert.Equal(-1, model.GroupIndexOfLine(-1));
        Assert.Equal(-1, model.GroupIndexOfLine(6));
        Assert.Equal(-1, new BlameModel(0).GroupIndexOfLine(0));
    }

    [Fact]
    public void Uncommitted_ZeroShaIsDetected()
    {
        Assert.True(Commit(new string('0', 40), "Not Committed Yet").IsUncommitted);
        Assert.False(Ann.IsUncommitted);
    }

    private static BlameCommit Commit(string sha, string author) =>
        new(sha, author, author + "@example.invalid", DateTimeOffset.UnixEpoch, "summary", false, null, null, "f.txt");

    private static BlameEntry Entry(BlameCommit commit, int final, int count) => new(commit, final, final, count);
}
