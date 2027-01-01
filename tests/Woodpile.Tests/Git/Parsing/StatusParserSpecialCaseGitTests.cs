using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Parsing;

[Trait("Category", "Integration")]
public sealed class StatusParserSpecialCaseGitTests
{
    [Fact]
    public async Task ReadStatusAsync_NewRepositoryWithStagedFile_ReportsBranchAndAddedFile()
    {
        using var repo = new TempRepo();
        repo.WriteFile("first.txt", "content");
        repo.Run("add", "first.txt");

        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("main", status.Branch);
        var change = Assert.Single(status.Changes);
        Assert.Equal(new FileChange("first.txt", null, FileChangeStatus.Added, IsStaged: true), change with { Version = null });
    }
}
