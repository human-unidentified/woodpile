using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class RebaseDropRuleTests
{
    private const double Height = 40;

    [Theory]
    [InlineData(2, 5, "Between 2")]
    [InlineData(2, 20, "Into 2")]
    [InlineData(2, 35, "Between 3")]
    [InlineData(0, 5, null)]
    [InlineData(0, 35, null)]
    [InlineData(1, 5, null)]
    [InlineData(1, 20, "Into 1")]
    [InlineData(-1, 0, null)]
    [InlineData(9, 0, "Between 4")]
    public void RowsOfOneCommit(int line, double offset, string? expected)
    {
        var lines = Lines(Row("a"), Row("b"), Row("c"), Row("d"));

        Assert.Equal(expected, Find(lines, lines[0].Item, (line * Height) + offset));
    }

    [Fact]
    public void AboveTheFirstLine_GoesToTheTop()
    {
        var lines = Lines(Row("a"), Row("b"), Row("c"));

        Assert.Equal("Between 0", Find(lines, lines[2].Item, -10));
    }

    // Lines: a, [b c] open as header, c, b, then d.
    [Theory]
    [InlineData(1, 35, "Into 1")]
    [InlineData(2, 20, "Into 1")]
    [InlineData(3, 35, "Between 2")]
    public void ARowOverAnOpenGroup(int line, double offset, string? expected)
    {
        var lines = Lines(Row("a"), OpenGroup("b", "c"), Row("d"));

        Assert.Equal(expected, Find(lines, lines[0].Item, (line * Height) + offset));
    }

    [Theory]
    [InlineData(1, 5, "Between 1")]
    [InlineData(2, 20, null)]
    [InlineData(3, 35, "Between 2")]
    public void AMemberOverItsOwnGroup(int line, double offset, string? expected)
    {
        var lines = Lines(Row("a"), OpenGroup("b", "c"), Row("d"));

        Assert.Equal(expected, Find(lines, lines[2].Item, (line * Height) + offset));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ADeletedCommit_NeverSquashes(bool draggedDeleted, bool targetDeleted)
    {
        var lines = Lines(Row("a", draggedDeleted), Row("b"), Row("c", targetDeleted));

        for (var y = 0.0; y < lines.Count * Height; y++)
        {
            Assert.DoesNotContain("Into 2", Find(lines, lines[0].Item, y) ?? string.Empty);
        }
    }

    private static string? Find(IReadOnlyList<RebaseRowBounds> lines, RebaseListItem dragged, double y) =>
        RebaseDropRule.Find(lines, dragged, y) is { } drop ? $"{drop.Kind} {drop.Index}" : null;

    private static (RebaseRow Row, bool IsOpen) Row(string sha, bool isDeleted = false) =>
        (new RebaseRow([Commit(sha)], IsDeleted: isDeleted), false);

    private static (RebaseRow Row, bool IsOpen) OpenGroup(string older, string newer) =>
        (new RebaseRow([Commit(older), Commit(newer)], "Both"), true);

    private static RebaseCommit Commit(string sha) => new(sha, ["base"], "Ann", DateTimeOffset.UnixEpoch, sha);

    private static List<RebaseRowBounds> Lines(params (RebaseRow Row, bool IsOpen)[] rows)
    {
        var items = rows.SelectMany((row, index) => new[] { new RebaseListItem(index, row.Row, null, row.IsOpen, DateTimeOffset.UnixEpoch) }
            .Concat(row.IsOpen
                ? row.Row.Commits.Reverse().Select(commit => new RebaseListItem(index, row.Row, commit, false, DateTimeOffset.UnixEpoch))
                : []));
        return items.Select((item, line) => new RebaseRowBounds(item, line * Height, (line + 1) * Height)).ToList();
    }
}
