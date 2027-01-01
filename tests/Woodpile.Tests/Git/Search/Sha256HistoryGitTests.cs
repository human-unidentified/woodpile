using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Search;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Search;

[Trait("Category", "Integration")]
public sealed class Sha256HistoryGitTests : IDisposable
{
    private readonly string _path = Directory.CreateTempSubdirectory("woodpile-sha256-").FullName;

    [Fact]
    public async Task AddBatch_Sha256Repository_SaysThatItIsNotSupported()
    {
        using var other = new TempRepo();
        await other.Runner.RunAsync(_path, ["init", "--quiet", "-b", "main", "--object-format=sha256"], cancellationToken: TestContext.Current.CancellationToken);
        await other.Runner.RunAsync(_path, ["-c", "user.name=T", "-c", "user.email=t@example.invalid", "commit", "--quiet", "--allow-empty", "-m", "First"], cancellationToken: TestContext.Current.CancellationToken);
        var commits = new List<Commit>();
        await foreach (var commit in new LogParser(other.Runner).ReadHistoryAsync(_path, HistoryScope.AllBranches, TestContext.Current.CancellationToken))
        {
            commits.Add(commit);
        }

        var exception = Assert.ThrowsAny<Exception>(() => new HistoryIndex().AddBatch(commits));

        Assert.Equal("SHA-256 repositories are not supported.", UiErrors.HistoryFailed(null, exception));
    }

    public void Dispose() => TestDirectory.Delete(_path);
}
