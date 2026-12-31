using System.Globalization;
using Woodpile.App.ViewModels;
using Woodpile.Git.Running;

namespace Woodpile.Tests.App;

public sealed class CommitSearchTests
{
    [Fact]
    public async Task GitThatFailsInTheMiddle_KeepsTheMatchesAndReportsTheStop()
    {
        var found = new List<int>();

        var completed = await CommitSearch.ReadAsync(Lines(3, fail: true), Position, Add(found));

        Assert.False(completed);
        Assert.Equal([0, 1, 2], found);
        Assert.Equal("Found 3, search stopped", CommitSearch.Summary(found.Count, stopped: true));
    }

    [Fact]
    public async Task CompleteSearch_PassesEveryKnownCommit()
    {
        var found = new List<int>();

        var completed = await CommitSearch.ReadAsync(Lines(250, fail: false), Position, Add(found));

        Assert.True(completed);
        Assert.Equal(Enumerable.Range(0, 250), found);
        Assert.Equal("Found 250", CommitSearch.Summary(found.Count));
    }

    private static int Position(string sha) => int.Parse(sha, CultureInfo.InvariantCulture);

    private static Func<IReadOnlyList<int>, Task> Add(List<int> found) => positions =>
    {
        found.AddRange(positions);
        return Task.CompletedTask;
    };

    private static async IAsyncEnumerable<string> Lines(int count, bool fail)
    {
        await Task.Yield();
        yield return "not a commit id";
        for (var i = 0; i < count; i++)
        {
            yield return i.ToString("D40", CultureInfo.InvariantCulture);
        }

        if (fail)
        {
            throw new GitException("git", ["log"], "repo", 128, "fatal: bad object");
        }
    }
}
