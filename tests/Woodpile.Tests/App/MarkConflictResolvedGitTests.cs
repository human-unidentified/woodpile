using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class MarkConflictResolvedGitTests : IAsyncLifetime
{
    private readonly TempRepo _repo = ConflictRepo.Create();
    private RepoTabViewModel _tab = null!;

    public async Task InitializeAsync() => _tab = await TestTab.OpenAsync(_repo, new InlineUiDispatcher());

    public Task DisposeAsync()
    {
        _tab.Dispose();
        _repo.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task MergeAbortedDuringTheQuestion_RunsNothing()
    {
        var shown = await StartAsync("merge", "one");
        _repo.WriteFile("a.txt", "resolved");
        _repo.Run("merge", "--abort");

        Assert.Equal(OperationIdentityReader.ChangedMessage, await _tab.MarkConflictResolvedAsync("a.txt", shown));

        Assert.Equal("main", ReadFile());
        Assert.Empty(_repo.Run("status", "--porcelain").StandardOutput);
    }

    [Fact]
    public async Task AnotherMergeDuringTheQuestion_KeepsItsConflict()
    {
        var shown = await StartAsync("merge", "one");
        _repo.Run("merge", "--abort");
        ConflictRepo.RunConflict(_repo, "merge", "two");
        var conflict = ReadFile();

        Assert.Equal(OperationIdentityReader.ChangedMessage, await _tab.MarkConflictResolvedAsync("a.txt", shown, allowConflictMarkers: true));

        Assert.Equal(conflict, ReadFile());
        Assert.NotEmpty(_repo.Run("ls-files", "--unmerged", "--", "a.txt").StandardOutput);
    }

    [Fact]
    public async Task SameOperation_MarksResolved()
    {
        var shown = await StartAsync("merge", "one");
        _repo.WriteFile("a.txt", "resolved");

        Assert.Null(await _tab.MarkConflictResolvedAsync("a.txt", shown));

        Assert.Empty(_repo.Run("ls-files", "--unmerged", "--", "a.txt").StandardOutput);
        Assert.Contains("a.txt", _repo.Run("diff", "--cached", "--name-only").StandardOutput);
    }

    private async Task<OperationIdentity> StartAsync(params string[] arguments)
    {
        ConflictRepo.RunConflict(_repo, arguments);
        await _tab.ShowCurrentStatusAsync();
        return _tab.ShownOperation;
    }

    private string ReadFile() => File.ReadAllText(Path.Combine(_repo.RepoPath, "a.txt"));
}
