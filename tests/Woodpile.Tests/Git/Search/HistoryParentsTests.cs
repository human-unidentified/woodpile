using System.Globalization;
using Woodpile.Git.Model;
using Woodpile.Git.Search;

namespace Woodpile.Tests.Git.Search;

// HistoryRow takes its parents from HistoryIndex.GetParents.
public sealed class HistoryParentsTests
{
    private static readonly string MergeSha = new('a', 40);
    private static readonly string FirstParentSha = new('b', 40);
    private static readonly string SecondParentSha = new('c', 40);
    private static readonly string RootSha = new('d', 40);

    [Fact]
    public void GetParents_ReturnsTheParentsOfEachCommit()
    {
        var index = CreateIndex();

        Assert.Equal([FirstParentSha, SecondParentSha], index.GetParents(0));
        Assert.Empty(index.GetParents(1));
        Assert.Equal([RootSha], index.GetParents(2));
    }

    [Fact]
    public void GetParents_SameCommitTwice_GivesEqualValues()
    {
        var index = CreateIndex();

        Assert.True(index.GetParents(0).Equals((object)index.GetParents(0)));
    }

    [Fact]
    public void GetParents_MoreCommitsThanTheInitialCapacity_KeepsAllParents()
    {
        var index = new HistoryIndex();
        var commits = Enumerable.Range(0, 3000)
            .Select(number => Commit(number.ToString("x40", CultureInfo.InvariantCulture), (number + 1).ToString("x40", CultureInfo.InvariantCulture)))
            .ToList();

        index.AddBatch(commits);

        Assert.Equal([3000.ToString("x40", CultureInfo.InvariantCulture)], index.GetParents(2999));
    }

    private static HistoryIndex CreateIndex()
    {
        var index = new HistoryIndex();
        index.AddBatch(
        [
            Commit(MergeSha, FirstParentSha, SecondParentSha),
            Commit(RootSha),
            Commit(FirstParentSha, RootSha),
        ]);
        return index;
    }

    private static Commit Commit(string sha, params string[] parents) =>
        new(sha, parents, "Author", "author@example.com", DateTimeOffset.UnixEpoch, "Subject");
}
