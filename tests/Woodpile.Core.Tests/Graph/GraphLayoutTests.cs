using Woodpile.Core.Graph;
using Woodpile.Core.Model;

namespace Woodpile.Core.Tests.Graph;

public sealed class GraphLayoutTests
{
    [Fact]
    public void LinearHistory_StaysInOneLane()
    {
        var rows = Build(
            Commit("c2", "c1"),
            Commit("c1"));

        Assert.All(rows, row => Assert.Equal(0, row.Lane));
        Assert.All(rows, row => Assert.Equal([0], row.ActiveLanes));
        Assert.All(rows, row => Assert.Empty(row.Connections));
    }

    [Fact]
    public void BranchAndMerge_CreatesSecondLaneAndMergesBack()
    {
        var rows = Build(
            Commit("m", "b", "c"),
            Commit("b", "a"),
            Commit("c", "a"),
            Commit("a"));

        Assert.Equal(0, rows[0].Lane);
        Assert.Equal([0, 1], rows[0].ActiveLanes);
        Assert.Equal([new GraphConnection(0, 1)], rows[0].Connections);

        Assert.Equal(0, rows[1].Lane);
        Assert.Equal([0, 1], rows[1].ActiveLanes);
        Assert.Empty(rows[1].Connections);

        Assert.Equal(1, rows[2].Lane);
        Assert.Equal([0, 1], rows[2].ActiveLanes);
        Assert.Empty(rows[2].Connections);

        Assert.Equal(0, rows[3].Lane);
        Assert.Equal([0, 1], rows[3].ActiveLanes);
        Assert.Equal([new GraphConnection(1, 0)], rows[3].Connections);
    }

    [Fact]
    public void TwoParallelBranches_KeepSeparateLanes()
    {
        var rows = Build(
            Commit("x1", "x0"),
            Commit("y1", "y0"),
            Commit("x0"),
            Commit("y0"));

        Assert.Equal(0, rows[0].Lane);
        Assert.Equal([0], rows[0].ActiveLanes);

        Assert.Equal(1, rows[1].Lane);
        Assert.Equal([0, 1], rows[1].ActiveLanes);
        Assert.Empty(rows[1].Connections);

        Assert.Equal(0, rows[2].Lane);
        Assert.Equal([0, 1], rows[2].ActiveLanes);

        Assert.Equal(1, rows[3].Lane);
        Assert.Equal([1], rows[3].ActiveLanes);
    }

    [Fact]
    public void OctopusMerge_AssignsThreeParentsToSeparateLanes()
    {
        var rows = Build(Commit("m", "p1", "p2", "p3"));

        var row = Assert.Single(rows);
        Assert.Equal(0, row.Lane);
        Assert.Equal([0, 1, 2], row.ActiveLanes);
        Assert.Equal(
            [new GraphConnection(0, 1), new GraphConnection(0, 2)],
            row.Connections);
    }

    [Fact]
    public void ExtraParent_ReusesLaneAlreadyWaitingForIt()
    {
        var rows = Build(
            Commit("m", "b", "c"),
            Commit("b", "d", "c"));

        Assert.Equal(0, rows[1].Lane);
        Assert.Equal([new GraphConnection(0, 1)], rows[1].Connections);
        Assert.Equal([0, 1], rows[1].ActiveLanes);
    }

    [Fact]
    public void AdditionalParent_FillsFreedLaneBeforeAddingNewOne()
    {
        var rows = Build(
            Commit("a", "b"),
            Commit("b"),
            Commit("c", "d", "e"));

        Assert.Equal(0, rows[0].Lane);
        Assert.Equal(0, rows[1].Lane);
        Assert.Equal(0, rows[2].Lane);
        Assert.Equal([0, 1], rows[2].ActiveLanes);
        Assert.Equal([new GraphConnection(0, 1)], rows[2].Connections);
    }

    private static List<GraphRow> Build(params Commit[] commits)
    {
        var layout = new GraphLayout();
        return layout.Build(commits).ToList();
    }

    private static Commit Commit(string sha, params string[] parents) => new(
        sha,
        parents,
        "Test Author",
        "author@example.invalid",
        DateTimeOffset.UnixEpoch,
        $"Commit {sha}");
}
