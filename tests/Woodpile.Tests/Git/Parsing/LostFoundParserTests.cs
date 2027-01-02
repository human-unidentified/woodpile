using Woodpile.Git.Parsing;

namespace Woodpile.Tests.Git.Parsing;

public sealed class LostFoundParserTests
{
    private static readonly string A = new('a', 40);
    private static readonly string B = new('b', 40);
    private static readonly string C = new('c', 40);
    private static readonly string D = new('d', 40);

    [Fact]
    public void ParseFsck_TakesOnlyDanglingCommits() =>
        Assert.Equal(
            [A, B],
            LostFoundParser.ParseFsck(
                $"dangling commit {A}\ndangling blob {C}\ndangling tree {C}\ndangling tag {C}\r\nmissing commit {C}\ndangling commit\ndangling commit xyz\ndangling commit {B}\r\n"));

    [Fact]
    public void Parse_EmptyOutput_IsEmpty()
    {
        Assert.Empty(LostFoundParser.ParseFsck(string.Empty));
        Assert.Empty(LostFoundParser.ParseReflog(string.Empty));
        Assert.Empty(LostFoundParser.ParseCommits(string.Empty));
    }

    [Fact]
    public void ParseReflog_KeepsTheNewestEntry_AndPrefersTheBranch()
    {
        var entries = LostFoundParser.ParseReflog(
            $"{A}\x001fHEAD@{{20}}\x001freset: moving to HEAD~1\0"
            + $"{A}\x001ffeature/a@{{20}}\x001fcommit: Добавить файл\x001f!\0"
            + $"{A}\x001fmain@{{10}}\x001fcommit: Old\0"
            + $"{B}\x001fHEAD@{{5}}\x001f\0broken\0{C}\x001fHEAD\x001fno time\0");

        Assert.Equal([A, B], entries.Keys.Order());
        Assert.Equal(new("feature/a", "20", "commit: Добавить файл\x001f!"), entries[A]);
        Assert.Equal(new("HEAD", "5", string.Empty), entries[B]);
    }

    [Fact]
    public void Build_ListsOnlyTips_NewestFirst_UpToTheLimit()
    {
        var list = Build(1, $"{A}\x001f{B}\x001f10\x001fTip\0{B}\x001f\x001f9\x001fBelow the tip\0{C}\x001f{D}\x001f20\x001fНовый\0bad\0");

        var commit = Assert.Single(list.Commits);
        Assert.Equal((C, "Новый", 1, false), (commit.Sha, commit.Subject, commit.ParentCount, commit.IsStash));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(20), commit.CreatedAt);
        Assert.Equal(2, list.CommitCount);
        Assert.Empty(list.Stashes);
    }

    [Theory]
    [InlineData("WIP on main: 1234567 Work", true)]
    [InlineData("On feature/a: my: text", true)]
    [InlineData("WIP on (no branch): 1234567 Work", true)]
    [InlineData("Merge branch 'a'", false)]
    public void Build_Stash_NeedsTheMessageAndTheIndexCommit(string subject, bool isStash)
    {
        // A is the stash, B its index commit and C the lost commit below.
        var list = Build(10, $"{A}\x001f{C} {B}\x001f10\x001f{subject}\0{B}\x001f{C}\x001f10\x001findex on main: 1\0{C}\x001f\x001f5\x001fBase\0");

        Assert.Equal(isStash ? [A] : [], list.Stashes.Select(stash => stash.Sha));
        Assert.Equal([isStash ? C : A], list.Commits.Select(commit => commit.Sha));
    }

    [Fact]
    public void Build_AMergeWithAStashLikeMessage_IsACommit()
    {
        var list = Build(10, $"{A}\x001f{C} {B}\x001f10\x001fOn main: merge\0{B}\x001f{D}\x001f10\x001fOther\0");

        Assert.Equal(A, Assert.Single(list.Commits).Sha);
        Assert.Empty(list.Stashes);
    }

    [Fact]
    public void Build_ADeletedSnapshot_IsNotListed_ButTheCommitBelowIs()
    {
        var list = Build(10, $"{A}\x001f{B}\x001f10\x001fwoodpile snapshot of main\0{B}\x001f\x001f5\x001fWork\0");

        Assert.Equal(B, Assert.Single(list.Commits).Sha);
    }

    private static Woodpile.Git.Model.LostFoundList Build(int limit, string output) =>
        LostFoundParser.Build(
            LostFoundParser.ParseCommits(output),
            LostFoundParser.ParseReflog(string.Empty),
            limit,
            isIncomplete: false);
}
