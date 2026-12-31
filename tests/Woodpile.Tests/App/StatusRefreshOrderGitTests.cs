using System.Collections.Concurrent;
using Woodpile.App.ViewModels;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

/// <summary>Status refreshes that overlap, as with a slow git status.</summary>
[Trait("Category", "Integration")]
public sealed class StatusRefreshOrderGitTests : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new();
    private readonly StatusGates _git = new();

    public StatusRefreshOrderGitTests() =>
        SharedStart.CopyTo(_repo, nameof(StatusRefreshOrderGitTests), repo =>
        {
            repo.WriteFile("base.txt", "base");
            repo.Commit("Initial commit");
        });

    public void Dispose() => _repo.Dispose();

    [Fact]
    public Task OlderStatus_ShowsWhileANewerOneStillRuns() => UiThread.Run(async () =>
    {
        using var tab = await OpenAsync();
        _repo.WriteFile("first.txt", "first");
        var (older, olderGate) = await StartRefreshAsync(tab);
        var (newer, newerGate) = await StartRefreshAsync(tab);

        olderGate.SetResult();
        await older.WaitAsync(Limit);

        Assert.Equal("first.txt", Assert.Single(tab.UnstagedChanges).Path);
        newerGate.SetResult();
        await newer.WaitAsync(Limit);
    });

    [Fact]
    public Task OlderStatus_ThatEndsLast_DoesNotReplaceTheNewerOne() => UiThread.Run(async () =>
    {
        using var tab = await OpenAsync();
        _repo.WriteFile("first.txt", "first");
        var (older, olderGate) = await StartRefreshAsync(tab);
        _repo.WriteFile("second.txt", "second");
        var (newer, newerGate) = await StartRefreshAsync(tab);

        newerGate.SetResult();
        await newer.WaitAsync(Limit);
        olderGate.SetResult();
        await older.WaitAsync(Limit);

        Assert.Equal(2, tab.UnstagedChanges.Count);
    });

    [Fact]
    public Task OlderStatus_ThatIsStillFillingTheMessage_ChangesNothingAfterANewerOne() => UiThread.Run(async () =>
    {
        using var tab = await OpenAsync();
        _git.IsHolding = false;
        var pending = Path.Combine(_repo.RepoPath, ".git", "MERGE_MSG");
        File.WriteAllText(pending, "older");
        _ui.HoldNextInvoke = true;
        var older = tab.RefreshStatusAsync();
        await WaitUntilAsync(() => _ui.HeldInvoke is not null);
        File.WriteAllText(pending, "newer");
        _repo.WriteFile("first.txt", "first");
        await tab.RefreshStatusAsync();

        _ui.HeldInvoke!();
        await older.WaitAsync(Limit);

        Assert.Equal("newer", tab.CommitMessage);
    });

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var limit = new CancellationTokenSource(Limit);
        while (!condition())
        {
            await Task.Delay(10, limit.Token);
        }
    }

    private async Task<RepoTabViewModel> OpenAsync()
    {
        var tab = await TestTab.OpenAsync(_repo, _ui, runner: new GitRunner(_repo.Runner.ExecutablePath, _git));
        await tab.RefreshStatusAsync();
        await _ui.WaitForObservedAsync();
        _git.IsHolding = true;
        return tab;
    }

    // Returns when git has read the status. The refresh gets the result when the gate opens.
    private async Task<(Task Refresh, TaskCompletionSource Gate)> StartRefreshAsync(RepoTabViewModel tab)
    {
        // A fast git ends before the first await. The gate must not block the thread that opens it.
        var refresh = Task.Run(() => tab.RefreshStatusAsync());
        Assert.True(await _git.Read.WaitAsync(Limit));
        Assert.True(_git.Gates.TryDequeue(out var gate));
        return (refresh, gate);
    }

    private sealed class StatusGates : ICommandLog
    {
        public volatile bool IsHolding;

        public SemaphoreSlim Read { get; } = new(0);

        public ConcurrentQueue<TaskCompletionSource> Gates { get; } = new();

        public void Log(CommandLogEntry entry)
        {
            if (!IsHolding || !entry.Arguments.Contains("status"))
            {
                return;
            }

            var gate = new TaskCompletionSource();
            Gates.Enqueue(gate);
            Read.Release();
            gate.Task.Wait(Limit);
        }
    }
}
