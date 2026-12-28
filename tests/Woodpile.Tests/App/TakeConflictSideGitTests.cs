using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class TakeConflictSideGitTests : IDisposable
{
    private readonly TempRepo _repo = ConflictRepo.Create();
    private readonly InlineUiDispatcher _ui = new();
    private RepoTabViewModel _tab = null!;

    public void Dispose()
    {
        _tab.Dispose();
        _repo.Dispose();
    }

    private async Task OpenAsync() => _tab = await TestTab.OpenAsync(_repo, _ui);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task MergeAbortedDuringTheQuestion_KeepsTheFile(bool ours) => UiThread.Run(async () =>
    {
        await OpenAsync();

        var shown = await StartAsync("merge", "one");
        _repo.Run("merge", "--abort");

        Assert.Equal(OperationIdentityReader.ChangedMessage, await _tab.TakeConflictSideAsync("a.txt", ours, shown));

        Assert.Equal("main", ReadFile());
        Assert.Empty(_repo.Run("status", "--porcelain").StandardOutput);
    });

    [Fact]
    public Task AnotherMergeDuringTheQuestion_KeepsItsConflict() => UiThread.Run(async () =>
    {
        await OpenAsync();

        var shown = await StartAsync("merge", "one");
        _repo.Run("merge", "--abort");
        ConflictRepo.RunConflict(_repo, "merge", "two");
        var conflict = ReadFile();

        Assert.Equal(OperationIdentityReader.ChangedMessage, await _tab.TakeConflictSideAsync("a.txt", ours: true, shown));

        Assert.Equal(conflict, ReadFile());
        Assert.NotEmpty(_repo.Run("ls-files", "--unmerged", "--", "a.txt").StandardOutput);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task FileResolvedInATerminalDuringTheQuestion_StaysResolved(bool ours) => UiThread.Run(async () =>
    {
        await OpenAsync();

        var shown = await StartAsync("merge", "one");
        _repo.WriteFile("a.txt", "resolved");
        _repo.Run("add", "a.txt");

        Assert.Contains("not in conflict any more", await _tab.TakeConflictSideAsync("a.txt", ours, shown));

        Assert.Equal("resolved", ReadFile());
    });

    [Theory]
    [InlineData(true, "main")]
    [InlineData(false, "one")]
    public Task SameOperation_TakesTheSide(bool ours, string expected) => UiThread.Run(async () =>
    {
        await OpenAsync();

        var shown = await StartAsync("merge", "one");

        Assert.Null(await _tab.TakeConflictSideAsync("a.txt", ours, shown));

        Assert.Equal(expected, ReadFile());
    });

    private async Task<OperationIdentity> StartAsync(params string[] arguments)
    {
        ConflictRepo.RunConflict(_repo, arguments);
        await _tab.RefreshStatusAsync();
        return _tab.ShownOperation;
    }

    private string ReadFile() => File.ReadAllText(Path.Combine(_repo.RepoPath, "a.txt"));
}
