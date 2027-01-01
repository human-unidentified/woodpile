using Woodpile.Git.Model;
using Woodpile.Git.Search;

namespace Woodpile.Tests.Git.Search;

public sealed class SearchTests
{
    [Fact]
    public void SearchQuery_ParsesPrefixesCaseInsensitively()
    {
        Assert.Equal(SearchField.All, SearchQuery.Parse("fix bug").Field);
        Assert.Equal("fix bug", SearchQuery.Parse("fix bug").Text);

        var author = SearchQuery.Parse("AUTHOR:Ivan Petrov");
        Assert.Equal(SearchField.Author, author.Field);
        Assert.Equal("Ivan Petrov", author.Text);

        Assert.Equal(SearchField.Message, SearchQuery.Parse("msg:commit").Field);
        Assert.Equal(SearchField.Sha, SearchQuery.Parse("sha:abc12").Field);
        Assert.Equal(SearchField.File, SearchQuery.Parse("file:src/app").Field);
        Assert.True(SearchQuery.Parse("   ").IsEmpty);
        Assert.True(SearchQuery.Parse("sha:").IsEmpty);
    }

    [Fact]
    public void HistoryIndex_SearchesSubjectAuthorAndShaPrefix()
    {
        var index = new HistoryIndex();
        index.AddBatch(
        [
            Commit("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "Ivan", "Fix login", 100),
            Commit("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "Anna", "Update docs", 200),
            Commit("cccccccccccccccccccccccccccccccccccccccc", "Ivan", "Fix logout", 300),
        ]);

        Assert.Equal([0, 2], index.SearchMetadata(SearchQuery.Parse("IVAN"), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([2], index.SearchMetadata(SearchQuery.Parse("msg:logout"), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([1], index.SearchMetadata(SearchQuery.Parse("BBBB"), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([1], index.SearchMetadata(SearchQuery.Parse("sha:bbbbbb"), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(index.SearchMetadata(SearchQuery.Parse("file:docs"), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(1, index.IndexOfSha("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"));
        Assert.Equal(1, index.TryGetIndex("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"));
        Assert.Equal(-1, index.TryGetIndex("not-a-sha"));
    }

    private static Commit Commit(string sha, string author, string subject, long timestamp) =>
        new(sha, [], author, $"{author.ToLowerInvariant()}@example.invalid", DateTimeOffset.FromUnixTimeSeconds(timestamp), subject);
}
