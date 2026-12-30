using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class RepoTabViewModelGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new() { HoldPosts = true };

    public void Dispose() => _repo.Dispose();

    [Fact]
    public Task TwoRepositoryChanges_StartOneRefresh() => UiThread.Run(async () =>
    {
        using var tab = await TestTab.OpenAsync(_repo, _ui, liveWatcher: true);

        tab.OnRepositoryChanged(null, RepoChangeKind.Status);
        tab.OnRepositoryChanged(null, RepoChangeKind.Refs);

        Assert.Equal(1, _ui.PostedCount);
    });

    [Fact]
    public Task RefreshStatus_DuringARebase_OffersToSkipACommit() => UiThread.Run(async () =>
    {
        CommitFile("base");
        _repo.Branch("topic");
        CommitFile("main");
        _repo.Checkout("topic");
        CommitFile("topic");
        var rebase = await _repo.Runner.RunAsync(_repo.RepoPath, ["rebase", "main"], new GitOptions { ThrowOnError = false });
        Assert.NotEqual(0, rebase.ExitCode);
        using var tab = await TestTab.OpenAsync(_repo, _ui);

        await tab.RefreshStatusAsync();

        Assert.Equal("rebase", tab.SkipOperationName);
        Assert.True(tab.CanSkipOperation);
        await _ui.WaitForObservedAsync();
    });

    [Fact]
    public Task RefreshStatus_TracksTheHeadStateForABranchAndADetachedHead() => UiThread.Run(async () =>
    {
        CommitFile("base");
        using var tab = await TestTab.OpenAsync(_repo, _ui);

        await tab.RefreshStatusAsync();

        Assert.False(tab.Head.IsDetached);
        Assert.Equal("main", tab.Head.Branch);
        Assert.Equal("main", tab.BranchName);

        _repo.Run("checkout", "--quiet", "--detach");
        await tab.RefreshStatusAsync();

        Assert.True(tab.Head.IsDetached);
        Assert.Null(tab.Head.Branch);
        Assert.Equal("detached HEAD", tab.BranchName);
        await _ui.WaitForObservedAsync();
    });

    [Fact]
    public Task Refresh_WithABrokenStatus_StillShowsTheBranchesAndReportsIt() => UiThread.Run(async () =>
    {
        CommitFile("base");
        using var tab = await TestTab.OpenAsync(_repo, _ui, liveWatcher: true);
        var message = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        tab.RefreshFailed += text => message.TrySetResult(text);
        _repo.Branch("added");
        File.WriteAllText(Path.Combine(_repo.RepoPath, ".git", "index"), "broken");

        tab.OnRepositoryChanged(null, RefreshParts.All);
        _ui.RunPosted();

        Assert.StartsWith("Could not refresh all parts of the view.", await message.Task.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Contains("added", tab.LocalBranchNames);
        await _ui.WaitForObservedAsync();
    });

    [Fact]
    public Task SetAutoFetchMinutes_StartsAndStopsTheTimer() => UiThread.Run(async () =>
    {
        using var tab = await TestTab.OpenAsync(_repo, _ui);
        var timer = Assert.Single(_ui.Timers, timer => timer.Interval == TimeSpan.Zero);

        tab.SetAutoFetchMinutes(5);
        Assert.True(timer.IsEnabled);
        Assert.Equal(TimeSpan.FromMinutes(5), timer.Interval);

        tab.SetAutoFetchMinutes(0);
        Assert.False(timer.IsEnabled);
    });

    [Fact]
    public Task Dispose_StopsTheTimers() => UiThread.Run(async () =>
    {
        var tab = await TestTab.OpenAsync(_repo, _ui);
        tab.Progress.Begin("Fetching", "origin");
        _ui.Timers.ForEach(timer => timer.Start());

        tab.Dispose();

        // The timer of the progress sheet stops when its command ends, not with the tab.
        var progressTimer = Assert.Single(_ui.Timers, timer => timer.IsEnabled);
        Assert.Equal(TimeSpan.FromMilliseconds(100), progressTimer.Interval);
        tab.Progress.Complete(null);
        Assert.DoesNotContain(_ui.Timers, timer => timer.IsEnabled);
    });

    private void CommitFile(string content)
    {
        _repo.WriteFile("file.txt", content);
        _repo.Commit(content);
    }
}
