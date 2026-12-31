using System.Globalization;
using Woodpile.Git.Model;
using Woodpile.Git.Search;

namespace Woodpile.Tests.Git.Search;

public sealed class HistoryIndexLookupTests
{
    [Fact]
    public void IndexOfSha_AfterEachBatch_FindsOldAndNewCommits()
    {
        var index = new HistoryIndex();
        for (var batch = 0; batch < 3; batch++)
        {
            index.AddBatch([Commit(2 * batch), Commit((2 * batch) + 1)]);

            for (var number = 0; number < index.Count; number++)
            {
                Assert.Equal(number, index.IndexOfSha(Sha(number)));
            }

            Assert.Equal(-1, index.IndexOfSha(Sha(index.Count)));
        }
    }

    private static string Sha(int number) => number.ToString("x40", CultureInfo.InvariantCulture);

    private static Commit Commit(int number) =>
        new(Sha(number), [], "Author", "author@example.com", DateTimeOffset.UnixEpoch, "Subject");
}
