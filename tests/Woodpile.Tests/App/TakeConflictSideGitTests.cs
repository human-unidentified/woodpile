using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class TakeConflictSideGitTests : IAsyncLifetime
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MergeAbortedDuringTheQuestion_KeepsTheFile(bool ours)
    {
        var shown = await StartAsync("merge", "one");
        _repo.Run("merge", "--abort");

        Assert.Equal(OperationIdentityReader.ChangedMessage, await _tab.TakeConflictSideAsync("a.txt", ours, shown));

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

        Assert.Equal(OperationIdentityReader.ChangedMessage, await _tab.TakeConflictSideAsync("a.txt", ours: true, shown));

        Assert.Equal(conflict, ReadFile());
        Assert.NotEmpty(_repo.Run("ls-files", "--unmerged", "--", "a.txt").StandardOutput);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FileResolvedInATerminalDuringTheQuestion_StaysResolved(bool ours)
    {
        var shown = await StartAsync("merge", "one");
        _repo.WriteFile("a.txt", "resolved");
        _repo.Run("add", "a.txt");

        Assert.Contains("not in conflict any more", await _tab.TakeConflictSideAsync("a.txt", ours, shown));

        Assert.Equal("resolved", ReadFile());
    }

    [Theory]
    [InlineData(true, "main")]
    [InlineData(false, "one")]
    public async Task SameOperation_TakesTheSide(bool ours, string expected)
    {
        var shown = await StartAsync("merge", "one");

        Assert.Null(await _tab.TakeConflictSideAsync("a.txt", ours, shown));

        Assert.Equal(expected, ReadFile());
    }

    private async Task<OperationIdentity> StartAsync(params string[] arguments)
    {
        ConflictRepo.RunConflict(_repo, arguments);
        await _tab.ShowCurrentStatusAsync();
        return _tab.ShownOperation;
    }

    private string ReadFile() => File.ReadAllText(Path.Combine(_repo.RepoPath, "a.txt"));
}
