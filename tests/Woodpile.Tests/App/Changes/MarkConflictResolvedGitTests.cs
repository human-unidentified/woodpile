using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class MarkConflictResolvedGitTests : IDisposable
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

    [Fact]
    public Task MergeAbortedDuringTheQuestion_RunsNothing() => UiThread.Run(async () =>
    {
        await OpenAsync();

        var shown = await StartAsync("merge", "one");
        _repo.WriteFile("a.txt", "resolved");
        _repo.Run("merge", "--abort");

        Assert.Equal(OperationIdentityReader.ChangedMessage, await _tab.MarkConflictResolvedAsync("a.txt", shown));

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

        Assert.Equal(OperationIdentityReader.ChangedMessage, await _tab.MarkConflictResolvedAsync("a.txt", shown, allowConflictMarkers: true));

        Assert.Equal(conflict, ReadFile());
        Assert.NotEmpty(_repo.Run("ls-files", "--unmerged", "--", "a.txt").StandardOutput);
    });

    [Fact]
    public Task SameOperation_MarksResolved() => UiThread.Run(async () =>
    {
        await OpenAsync();

        var shown = await StartAsync("merge", "one");
        _repo.WriteFile("a.txt", "resolved");

        Assert.Null(await _tab.MarkConflictResolvedAsync("a.txt", shown));

        Assert.Empty(_repo.Run("ls-files", "--unmerged", "--", "a.txt").StandardOutput);
        Assert.Contains("a.txt", _repo.Run("diff", "--cached", "--name-only").StandardOutput);
    });

    private async Task<OperationIdentity> StartAsync(params string[] arguments)
    {
        ConflictRepo.RunConflict(_repo, arguments);
        await _tab.RefreshStatusAsync();
        return _tab.ShownOperation;
    }

    private string ReadFile() => File.ReadAllText(Path.Combine(_repo.RepoPath, "a.txt"));
}
