using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class AutoSnapshotGitTests : IDisposable
{
    private static readonly SnapshotPreferences Preferences = new(AutoMinutes: 5, KeepDays: 7, KeepCount: 2, MaxFileMegabytes: 1);

    private readonly TempRepo _repo = new();
    private readonly AutoFetchCoordinator _coordinator = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task Run_SavesNewWorkAndKeepsTheLimit()
    {
        var snapshot = new AutoSnapshot(await OpenSessionAsync(), _coordinator, new InlineUiDispatcher(), log: null, CancellationToken.None);
        for (var i = 0; i < 4; i++)
        {
            _repo.WriteFile("a.txt", new string('x', i + 1));
            await snapshot.RunAsync(Preferences, Token);
            await snapshot.RunAsync(Preferences, Token);
        }

        var list = await ListAsync();
        Assert.Equal(2, list.Count);
        Assert.All(list, item => Assert.Equal(SnapshotKind.Auto, item.Kind));
        Assert.Equal("xxxx", _repo.Run("cat-file", "blob", $"{list[0].Sha}:a.txt").StandardOutput);
        Assert.False(_coordinator.IsAnyRunning);
    }

    [Fact]
    public async Task Run_WithABusyQueue_WaitsForTheNextTry()
    {
        var session = await OpenSessionAsync();
        _repo.WriteFile("a.txt", "work\n");
        var release = new TaskCompletionSource();
        var command = session.RunMutatingAsync(_ => release.Task, Token);
        var waits = 0;
        var snapshot = new AutoSnapshot(session, _coordinator, new InlineUiDispatcher(), log: null, CancellationToken.None)
        {
            WaitForRetry = async _ =>
            {
                waits++;
                Assert.Empty(await ListAsync());
                release.SetResult();
                await command;
            },
        };

        await snapshot.RunAsync(Preferences, Token);

        Assert.Equal(1, waits);
        Assert.Single(await ListAsync());
    }

    [Fact]
    public async Task Run_ThatFails_ThrowsNothing()
    {
        var snapshot = new AutoSnapshot(await OpenSessionAsync(), _coordinator, new InlineUiDispatcher(), log: null, CancellationToken.None);
        _repo.WriteFile("a.txt", "work\n");
        File.WriteAllText(Path.Combine(_repo.RepoPath, ".git", "index.lock"), string.Empty);

        await snapshot.RunAsync(Preferences, Token);

        Assert.Empty(await ListAsync());
    }

    [Fact]
    public Task Timer_FollowsTheSettingAndSaves() => UiThread.Run(async () =>
    {
        var ui = new InlineUiDispatcher();
        using var tab = await TestTab.OpenAsync(_repo, ui);
        _repo.WriteFile("a.txt", "work\n");

        tab.Snapshots.Use(Preferences with { AutoMinutes = 7 });
        var timer = Assert.Single(ui.Timers, timer => timer.Interval == TimeSpan.FromMinutes(7));
        Assert.True(timer.IsEnabled);
        timer.Tick();
        await ui.WaitForObservedAsync();
        Assert.Single(await ListAsync());

        tab.Snapshots.Use(Preferences with { AutoMinutes = 0 });
        Assert.False(timer.IsEnabled);
    });

    private Task<RepoSession> OpenSessionAsync() => RepoSession.OpenAsync(_repo.Runner, _repo.RepoPath, cancellationToken: Token);

    private Task<IReadOnlyList<WorktreeSnapshot>> ListAsync() => new SnapshotOps(_repo.Runner).ListAsync(_repo.RepoPath, Token);
}
