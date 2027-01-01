using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.App.Highlighting;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class RepoBrowserHistoryOptimizeGitTests
{
    private static readonly RepositoryHealth Healthy = new(false, false, true, false);
    private static readonly RepositoryHealth WithFilters = new(false, false, true, true);
    private static readonly RepositoryHealth UnknownFilters = new(false, false, true, false, false);

    [Fact]
    public async Task Hint_ShowsAfterTwoSeconds_WhenHealthHasNoChangedPathFilters()
    {
        using var repo = CreateRepo();
        var deps = new TestDependencies(() => Task.CompletedTask);
        var source = new ControlledHistorySource();
        using var host = new Host();
        var healthReads = 0;
        using var vm = await OpenBrowserAsync(
            repo,
            deps,
            host,
            source,
            _ =>
            {
                healthReads++;
                return Task.FromResult(Healthy);
            });
        await StartLoadingAsync(vm, source, expectedCalls: 1);

        var timer = HistoryTimer(deps);
        Assert.Equal(TimeSpan.FromSeconds(2), timer.Interval);
        Assert.True(timer.IsEnabled);
        Assert.False(vm.ShowHistoryOptimizeHint);
        Assert.False(vm.CanOptimizeHistory);
        Assert.Equal(0, healthReads);

        timer.Tick();

        Assert.False(timer.IsEnabled);
        Assert.Equal(1, healthReads);
        Assert.True(vm.ShowHistoryOptimizeHint);
        Assert.True(vm.CanOptimizeHistory);
        Assert.False(vm.IsOptimizingHistory);
    }

    [Fact]
    public async Task Hint_StaysHidden_WhenHealthHasChangedPathFilters()
    {
        using var repo = CreateRepo();
        var deps = new TestDependencies(() => Task.CompletedTask);
        var source = new ControlledHistorySource();
        using var host = new Host();
        var healthReads = 0;
        using var vm = await OpenBrowserAsync(
            repo,
            deps,
            host,
            source,
            _ =>
            {
                healthReads++;
                return Task.FromResult(WithFilters);
            });
        await StartLoadingAsync(vm, source, expectedCalls: 1);
        var timer = HistoryTimer(deps);

        timer.Tick();

        Assert.False(timer.IsEnabled);
        Assert.Equal(1, healthReads);
        Assert.False(vm.ShowHistoryOptimizeHint);
        Assert.False(vm.CanOptimizeHistory);
    }

    [Fact]
    public async Task Hint_StaysHidden_WhenPathFiltersAreUnknown()
    {
        using var repo = CreateRepo();
        var deps = new TestDependencies(() => Task.CompletedTask);
        var source = new ControlledHistorySource();
        using var host = new Host();
        var healthReads = 0;
        using var vm = await OpenBrowserAsync(
            repo,
            deps,
            host,
            source,
            _ =>
            {
                healthReads++;
                return Task.FromResult(UnknownFilters);
            });
        await StartLoadingAsync(vm, source, expectedCalls: 1);

        HistoryTimer(deps).Tick();

        Assert.Equal(1, healthReads);
        Assert.False(vm.ShowHistoryOptimizeHint);
        Assert.False(vm.CanOptimizeHistory);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Hint_StaysHidden_WhenHealthReadFails(bool gitError)
    {
        using var repo = CreateRepo();
        var deps = new TestDependencies(() => Task.CompletedTask);
        var source = new ControlledHistorySource();
        using var host = new Host();
        var healthReads = 0;
        using var vm = await OpenBrowserAsync(
            repo,
            deps,
            host,
            source,
            _ =>
            {
                healthReads++;
                Exception error = gitError
                    ? new GitException("git", ["log"], "/repo", 1, "failed")
                    : new IOException("failed");
                return Task.FromException<RepositoryHealth>(error);
            });
        await StartLoadingAsync(vm, source, expectedCalls: 1);
        var timer = HistoryTimer(deps);

        timer.Tick();

        Assert.False(timer.IsEnabled);
        Assert.Equal(1, healthReads);
        Assert.False(vm.ShowHistoryOptimizeHint);
        Assert.False(vm.CanOptimizeHistory);
    }

    [Fact]
    public async Task Hint_AndTimer_DoNotExist_WithoutOptimizeCallback()
    {
        using var repo = CreateRepo();
        var deps = new TestDependencies(optimizeAsync: null);
        var source = new ControlledHistorySource();
        using var host = new Host();
        var healthReads = 0;
        using var vm = await OpenBrowserAsync(
            repo,
            deps,
            host,
            source,
            _ =>
            {
                healthReads++;
                return Task.FromResult(Healthy);
            });
        await StartLoadingAsync(vm, source, expectedCalls: 1);

        Assert.DoesNotContain(deps.Ui.Timers, timer => timer.Interval == TimeSpan.FromSeconds(2));
        Assert.False(vm.ShowHistoryOptimizeHint);
        Assert.False(vm.CanOptimizeHistory);
        Assert.Equal(0, healthReads);
    }

    [Fact]
    public async Task Hint_HidesAndTimerStops_WhenFirstEntryArrives()
    {
        using var repo = CreateRepo();
        var deps = new TestDependencies(() => Task.CompletedTask);
        var source = new ControlledHistorySource();
        using var host = new Host();
        var healthReads = 0;
        using var vm = await OpenBrowserAsync(
            repo,
            deps,
            host,
            source,
            _ =>
            {
                healthReads++;
                return Task.FromResult(Healthy);
            });
        var script = await StartLoadingAsync(vm, source, expectedCalls: 1);
        var timer = HistoryTimer(deps);
        timer.Tick();
        Assert.True(vm.ShowHistoryOptimizeHint);
        Assert.False(timer.IsEnabled);

        script.Emit(HistoryCommit("1111111111111111111111111111111111111111", "One"));
        await WaitUntilAsync(() =>
            vm.History is { Entries.Count: > 0 }
            && !vm.ShowHistoryOptimizeHint
            && !vm.CanOptimizeHistory
            && !timer.IsEnabled);

        Assert.False(vm.ShowHistoryOptimizeHint);
        Assert.False(vm.CanOptimizeHistory);
        Assert.False(timer.IsEnabled);
        Assert.Equal(1, healthReads);
    }

    [Theory]
    [InlineData("complete")]
    [InlineData("fail")]
    public async Task Hint_DoesNotShow_AndTimerStops_WhenEmptyHistoryEndsOrFails(string ending)
    {
        using var repo = CreateRepo();
        var deps = new TestDependencies(() => Task.CompletedTask);
        var source = new ControlledHistorySource();
        using var host = new Host();
        var healthReads = 0;
        using var vm = await OpenBrowserAsync(
            repo,
            deps,
            host,
            source,
            _ =>
            {
                healthReads++;
                return Task.FromResult(Healthy);
            });
        var script = await StartLoadingAsync(vm, source, expectedCalls: 1);
        var timer = HistoryTimer(deps);
        Assert.True(timer.IsEnabled);

        if (ending == "complete")
        {
            script.Complete();
            await WaitUntilAsync(() =>
                vm.History is { HasReachedEnd: true, IsLoading: false }
                && !timer.IsEnabled
                && !vm.ShowHistoryOptimizeHint);
        }
        else
        {
            script.Fail(new IOException("failed"));
            await WaitUntilAsync(() =>
                vm.History is { CanRetry: true, IsLoading: false }
                && !timer.IsEnabled
                && !vm.ShowHistoryOptimizeHint);
        }

        Assert.False(timer.IsEnabled);
        Assert.False(vm.ShowHistoryOptimizeHint);
        Assert.False(vm.CanOptimizeHistory);
        Assert.Equal(0, healthReads);
    }

    [Theory]
    [InlineData("batch")]
    [InlineData("end")]
    [InlineData("dispose")]
    public async Task LateHealth_AfterHistoryChanges_DoesNotShowHint(string interruption)
    {
        using var repo = CreateRepo();
        var deps = new TestDependencies(() => Task.CompletedTask);
        var source = new ControlledHistorySource();
        using var host = new Host();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<RepositoryHealth>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tokenCanceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var vm = await OpenBrowserAsync(
            repo,
            deps,
            host,
            source,
            token =>
            {
                token.Register(() => tokenCanceled.TrySetResult());
                started.TrySetResult();
                return gate.Task;
            });
        var script = await StartLoadingAsync(vm, source, expectedCalls: 1);
        HistoryTimer(deps).Tick();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var healthTask = deps.Ui.Observed[^1].Task;
        Assert.False(vm.ShowHistoryOptimizeHint);

        if (interruption == "batch")
        {
            script.Emit(HistoryCommit("1111111111111111111111111111111111111111", "One"));
            await WaitUntilAsync(() => vm.History is { Entries.Count: > 0 });
        }
        else if (interruption == "end")
        {
            script.Complete();
            await WaitUntilAsync(() => vm.History is { HasReachedEnd: true, IsLoading: false });
        }
        else
        {
            Assert.True(vm.ShowHistoryOptimizeHint == false);
            vm.Dispose();
        }

        await tokenCanceled.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(tokenCanceled.Task.IsCompleted);
        gate.SetResult(Healthy);
        await healthTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.False(vm.ShowHistoryOptimizeHint);
        Assert.False(vm.CanOptimizeHistory);
        vm.Dispose();
    }

    [Fact]
    public async Task Hint_Hides_WhenHistoryBecomesHidden()
    {
        using var repo = CreateRepo();
        var deps = new TestDependencies(() => Task.CompletedTask);
        var source = new ControlledHistorySource();
        using var host = new Host();
        using var vm = await OpenBrowserAsync(repo, deps, host, source, _ => Task.FromResult(Healthy));
        await StartLoadingAsync(vm, source, expectedCalls: 1);
        HistoryTimer(deps).Tick();
        Assert.True(vm.ShowHistoryOptimizeHint);

        vm.DetailMode = BrowserDetailMode.Contents;

        Assert.False(vm.ShowHistoryOptimizeHint);
        Assert.False(vm.CanOptimizeHistory);
        Assert.True(vm.History!.IsSuspended);
        Assert.False(HistoryTimer(deps).IsEnabled);
    }

    [Fact]
    public async Task Hint_ResetsForNewRun_OnNodeAndFirstParentChange()
    {
        using var repo = CreateRepo();
        var deps = new TestDependencies(() => Task.CompletedTask);
        var source = new ControlledHistorySource();
        using var host = new Host();
        var healthReads = 0;
        using var vm = await OpenBrowserAsync(
            repo,
            deps,
            host,
            source,
            _ =>
            {
                healthReads++;
                return Task.FromResult(Healthy);
            });
        await StartLoadingAsync(vm, source, expectedCalls: 1);
        var timer = HistoryTimer(deps);
        timer.Tick();
        Assert.True(vm.ShowHistoryOptimizeHint);
        Assert.Equal(1, healthReads);

        source.AddScript();
        vm.SelectedRow = vm.Rows.Cast<RepoTreeRow>().Single(row => row.Path == "b.txt");
        await WaitUntilAsync(() =>
            source.Calls == 2
            && vm.History is { IsLoading: true, Entries.Count: 0 }
            && timer.IsEnabled
            && timer.StartCount == 2
            && !vm.ShowHistoryOptimizeHint);

        Assert.False(vm.ShowHistoryOptimizeHint);
        Assert.True(timer.IsEnabled);
        Assert.Equal(2, timer.StartCount);
        timer.Tick();
        Assert.True(vm.ShowHistoryOptimizeHint);
        Assert.Equal(2, healthReads);

        source.AddScript();
        vm.HistoryFirstParent = true;
        await WaitUntilAsync(() =>
            source.Calls == 3
            && vm.History is { IsLoading: true, Entries.Count: 0 }
            && timer.IsEnabled
            && timer.StartCount == 3
            && !vm.ShowHistoryOptimizeHint);

        Assert.False(vm.ShowHistoryOptimizeHint);
        Assert.True(timer.IsEnabled);
        Assert.Equal(3, timer.StartCount);
        timer.Tick();
        Assert.True(vm.ShowHistoryOptimizeHint);
        Assert.Equal(3, healthReads);
    }

    [Fact]
    public async Task Hint_AndTimer_StopOnDispose()
    {
        using var repo = CreateRepo();
        var deps = new TestDependencies(() => Task.CompletedTask);
        var source = new ControlledHistorySource();
        using var host = new Host();
        var vm = await OpenBrowserAsync(repo, deps, host, source, _ => Task.FromResult(Healthy));
        await StartLoadingAsync(vm, source, expectedCalls: 1);
        var timer = HistoryTimer(deps);
        timer.Tick();
        Assert.True(vm.ShowHistoryOptimizeHint);

        vm.Dispose();

        Assert.False(vm.ShowHistoryOptimizeHint);
        Assert.False(vm.CanOptimizeHistory);
        Assert.False(vm.IsOptimizingHistory);
        Assert.False(timer.IsEnabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OptimizeHistoryAsync_RunsOnceHidesHintAndRechecksHealthWithoutReload(bool healthStillUsable)
    {
        using var repo = CreateRepo();
        var optimizeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var optimizeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var optimizeCalls = 0;
        var healthCalls = 0;
        var deps = new TestDependencies(async () =>
        {
            optimizeCalls++;
            optimizeStarted.TrySetResult();
            await optimizeGate.Task;
        });
        var source = new ControlledHistorySource();
        using var host = new Host();
        using var vm = await OpenBrowserAsync(
            repo,
            deps,
            host,
            source,
            _ =>
            {
                healthCalls++;
                return Task.FromResult(healthCalls == 1 || healthStillUsable ? Healthy : WithFilters);
            });
        await StartLoadingAsync(vm, source, expectedCalls: 1);
        HistoryTimer(deps).Tick();
        Assert.True(vm.ShowHistoryOptimizeHint);

        var optimizeTask = vm.OptimizeHistoryAsync();
        await optimizeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(1, optimizeCalls);
        Assert.False(vm.ShowHistoryOptimizeHint);
        Assert.True(vm.IsOptimizingHistory);
        Assert.False(vm.CanOptimizeHistory);

        var repeated = vm.OptimizeHistoryAsync();
        Assert.True(repeated.IsCompletedSuccessfully);
        Assert.Equal(1, optimizeCalls);

        optimizeGate.SetResult();
        await optimizeTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.False(vm.IsOptimizingHistory);
        Assert.Equal(2, healthCalls);
        Assert.Equal(healthStillUsable, vm.ShowHistoryOptimizeHint);
        Assert.Equal(healthStillUsable, vm.CanOptimizeHistory);
        Assert.Equal(1, source.Calls);
        Assert.True(vm.History!.IsLoading);
        Assert.Empty(vm.History.Entries);
    }

    [Fact]
    public async Task OptimizeHistoryAsync_ExceptionResetsBusyReconcilesAndRethrows()
    {
        using var repo = CreateRepo();
        var healthCalls = 0;
        var deps = new TestDependencies(() => Task.FromException(new InvalidOperationException("failed")));
        var source = new ControlledHistorySource();
        using var host = new Host();
        using var vm = await OpenBrowserAsync(
            repo,
            deps,
            host,
            source,
            _ =>
            {
                healthCalls++;
                return Task.FromResult(Healthy);
            });
        await StartLoadingAsync(vm, source, expectedCalls: 1);
        HistoryTimer(deps).Tick();
        Assert.True(vm.ShowHistoryOptimizeHint);

        await Assert.ThrowsAsync<InvalidOperationException>(() => vm.OptimizeHistoryAsync());

        Assert.False(vm.IsOptimizingHistory);
        Assert.True(vm.ShowHistoryOptimizeHint);
        Assert.True(vm.CanOptimizeHistory);
        Assert.Equal(2, healthCalls);
        Assert.Equal(1, source.Calls);
    }

    [Theory]
    [InlineData("node")]
    [InlineData("mode")]
    [InlineData("dispose")]
    public async Task OptimizeHistoryAsync_ContextChangeOrDispose_DoesNotShowHintForOldRun(string change)
    {
        using var repo = CreateRepo();
        var optimizeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var optimizeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deps = new TestDependencies(async () =>
        {
            optimizeStarted.TrySetResult();
            await optimizeGate.Task;
        });
        var source = new ControlledHistorySource();
        using var host = new Host();
        var healthCalls = 0;
        var vm = await OpenBrowserAsync(
            repo,
            deps,
            host,
            source,
            _ =>
            {
                healthCalls++;
                return Task.FromResult(Healthy);
            });
        await StartLoadingAsync(vm, source, expectedCalls: 1);
        HistoryTimer(deps).Tick();
        Assert.True(vm.ShowHistoryOptimizeHint);

        var optimizeTask = vm.OptimizeHistoryAsync();
        await optimizeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        if (change == "node")
        {
            source.AddScript();
            vm.SelectedRow = vm.Rows.Cast<RepoTreeRow>().Single(row => row.Path == "b.txt");
            await WaitUntilAsync(() =>
                source.Calls == 2
                && vm.History is { IsLoading: true, Entries.Count: 0 }
                && !vm.ShowHistoryOptimizeHint);
        }
        else if (change == "mode")
        {
            vm.DetailMode = BrowserDetailMode.Contents;
        }
        else
        {
            vm.Dispose();
        }

        Assert.False(vm.ShowHistoryOptimizeHint);
        optimizeGate.SetResult();
        await optimizeTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.False(vm.IsOptimizingHistory);
        Assert.False(vm.ShowHistoryOptimizeHint);
        Assert.False(vm.CanOptimizeHistory);
        Assert.Equal(1, healthCalls);
        Assert.Equal(change == "node" ? 2 : 1, source.Calls);
        vm.Dispose();
    }

    [Theory]
    [InlineData("node", false)]
    [InlineData("node", true)]
    [InlineData("firstparent", false)]
    [InlineData("firstparent", true)]
    public async Task OptimizeCompletion_ReconcilesTimerForNewRunStartedWhileBusy(
        string change,
        bool tickDuringOptimize)
    {
        using var repo = CreateRepo();
        var optimizeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var optimizeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var healthCalls = 0;
        var deps = new TestDependencies(async () =>
        {
            optimizeStarted.TrySetResult();
            await optimizeGate.Task;
        });
        var source = new ControlledHistorySource();
        using var host = new Host();
        using var vm = await OpenBrowserAsync(
            repo,
            deps,
            host,
            source,
            _ =>
            {
                healthCalls++;
                return Task.FromResult(Healthy);
            });
        await StartLoadingAsync(vm, source, expectedCalls: 1);
        var timer = HistoryTimer(deps);
        timer.Tick();
        Assert.True(vm.ShowHistoryOptimizeHint);
        Assert.Equal(1, healthCalls);

        var optimizeTask = vm.OptimizeHistoryAsync();
        await optimizeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(vm.IsOptimizingHistory);

        source.AddScript();
        if (change == "node")
        {
            vm.SelectedRow = vm.Rows.Cast<RepoTreeRow>().Single(row => row.Path == "b.txt");
        }
        else
        {
            vm.HistoryFirstParent = true;
        }

        await WaitUntilAsync(() =>
            source.Calls == 2
            && vm.History is { IsLoading: true, Entries.Count: 0 }
            && timer.IsEnabled
            && timer.StartCount == 2
            && !vm.ShowHistoryOptimizeHint);
        Assert.True(timer.IsEnabled);
        Assert.Equal(2, timer.StartCount);
        Assert.Equal(1, healthCalls);
        Assert.False(vm.ShowHistoryOptimizeHint);
        if (tickDuringOptimize)
        {
            timer.Tick();
            Assert.False(timer.IsEnabled);
            Assert.Equal(1, healthCalls);
            Assert.False(vm.ShowHistoryOptimizeHint);
        }

        optimizeGate.SetResult();
        await optimizeTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.False(vm.IsOptimizingHistory);
        Assert.Equal(2, source.Calls);
        if (tickDuringOptimize)
        {
            Assert.Equal(2, healthCalls);
            Assert.False(timer.IsEnabled);
            Assert.True(vm.ShowHistoryOptimizeHint);
            Assert.True(vm.CanOptimizeHistory);
        }
        else
        {
            Assert.Equal(1, healthCalls);
            Assert.False(vm.ShowHistoryOptimizeHint);
            Assert.True(timer.IsEnabled);
            timer.Tick();
            Assert.Equal(2, healthCalls);
            Assert.True(vm.ShowHistoryOptimizeHint);
            Assert.True(vm.CanOptimizeHistory);
        }
    }

    [Theory]
    [InlineData("entry")]
    [InlineData("eof")]
    public async Task NewRunDuringOptimize_WhenEntryOrEndArrives_DoesNotShowHint(string ending)
    {
        using var repo = CreateRepo();
        var optimizeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var optimizeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var healthCalls = 0;
        var deps = new TestDependencies(async () =>
        {
            optimizeStarted.TrySetResult();
            await optimizeGate.Task;
        });
        var source = new ControlledHistorySource();
        using var host = new Host();
        using var vm = await OpenBrowserAsync(
            repo,
            deps,
            host,
            source,
            _ =>
            {
                healthCalls++;
                return Task.FromResult(Healthy);
            });
        await StartLoadingAsync(vm, source, expectedCalls: 1);
        var timer = HistoryTimer(deps);
        timer.Tick();
        Assert.True(vm.ShowHistoryOptimizeHint);
        Assert.Equal(1, healthCalls);

        var optimizeTask = vm.OptimizeHistoryAsync();
        await optimizeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var secondScript = source.AddScript();
        vm.SelectedRow = vm.Rows.Cast<RepoTreeRow>().Single(row => row.Path == "b.txt");
        await WaitUntilAsync(() =>
            source.Calls == 2
            && vm.History is { IsLoading: true, Entries.Count: 0 }
            && timer.IsEnabled
            && !vm.ShowHistoryOptimizeHint);

        if (ending == "entry")
        {
            secondScript.Emit(HistoryCommit("1111111111111111111111111111111111111111", "One"));
            await WaitUntilAsync(() =>
                vm.History is { Entries.Count: > 0 }
                && !timer.IsEnabled
                && !vm.ShowHistoryOptimizeHint);
        }
        else
        {
            secondScript.Complete();
            await WaitUntilAsync(() =>
                vm.History is { HasReachedEnd: true, IsLoading: false }
                && !timer.IsEnabled
                && !vm.ShowHistoryOptimizeHint);
        }

        Assert.False(timer.IsEnabled);
        Assert.False(vm.ShowHistoryOptimizeHint);
        optimizeGate.SetResult();
        await optimizeTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.False(vm.IsOptimizingHistory);
        Assert.False(vm.ShowHistoryOptimizeHint);
        Assert.False(vm.CanOptimizeHistory);
        Assert.False(timer.IsEnabled);
        Assert.Equal(1, healthCalls);
        Assert.Equal(2, source.Calls);
    }

    [Theory]
    [InlineData("node")]
    [InlineData("firstparent")]
    public async Task OptimizeException_ReconcilesNewRunAndRethrowsOriginalException(string change)
    {
        using var repo = CreateRepo();
        var optimizeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var optimizeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var healthCalls = 0;
        var deps = new TestDependencies(async () =>
        {
            optimizeStarted.TrySetResult();
            await optimizeGate.Task;
            throw new InvalidOperationException("optimize failed");
        });
        var source = new ControlledHistorySource();
        using var host = new Host();
        using var vm = await OpenBrowserAsync(
            repo,
            deps,
            host,
            source,
            _ =>
            {
                healthCalls++;
                return Task.FromResult(Healthy);
            });
        await StartLoadingAsync(vm, source, expectedCalls: 1);
        var timer = HistoryTimer(deps);
        timer.Tick();
        Assert.True(vm.ShowHistoryOptimizeHint);
        Assert.Equal(1, healthCalls);

        var optimizeTask = vm.OptimizeHistoryAsync();
        await optimizeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(vm.IsOptimizingHistory);
        Assert.False(vm.ShowHistoryOptimizeHint);

        source.AddScript();
        if (change == "node")
        {
            vm.SelectedRow = vm.Rows.Cast<RepoTreeRow>().Single(row => row.Path == "b.txt");
        }
        else
        {
            vm.HistoryFirstParent = true;
        }

        await WaitUntilAsync(() =>
            source.Calls == 2
            && vm.History is { IsLoading: true, Entries.Count: 0 }
            && timer.IsEnabled
            && !vm.ShowHistoryOptimizeHint);
        Assert.True(timer.IsEnabled);
        timer.Tick();
        Assert.False(timer.IsEnabled);
        Assert.Equal(1, healthCalls);

        optimizeGate.SetResult();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => optimizeTask);
        Assert.Equal("optimize failed", exception.Message);
        Assert.False(vm.IsOptimizingHistory);
        Assert.Equal(2, source.Calls);
        Assert.Equal(2, healthCalls);
        Assert.True(vm.ShowHistoryOptimizeHint);
        Assert.True(vm.CanOptimizeHistory);
        Assert.False(timer.IsEnabled);
    }

    private static TempRepo CreateRepo()
    {
        var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.WriteFile("b.txt", "one\n");
        repo.Commit("Base");
        return repo;
    }

    private static async Task<RepoBrowserViewModel> OpenBrowserAsync(
        TempRepo repo,
        TestDependencies deps,
        Host host,
        ControlledHistorySource source,
        Func<CancellationToken, Task<RepositoryHealth>> readHealth)
    {
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var ops = new RepoTreeOps(repo.Runner);
        var vm = new RepoBrowserViewModel(
            session,
            new RepoTreeCache(),
            host,
            "repo",
            BrowserReference.FromInitialReference("main"),
            _ => true,
            (value, token) => ops.ResolveCommitAsync(session.RepoPath, value, token),
            (treeish, token) => ops.ListAsync(session.RepoPath, treeish, token),
            dependencies: deps.Create(),
            historySource: source.Read,
            readHealth: readHealth);
        await vm.InitializeAsync();
        return vm;
    }

    private static async Task<Script> StartLoadingAsync(
        RepoBrowserViewModel vm,
        ControlledHistorySource source,
        int expectedCalls,
        string path = "a.txt")
    {
        vm.SelectedRow = vm.Rows.Cast<RepoTreeRow>().Single(row => row.Path == path);
        var script = source.AddScript();
        vm.DetailMode = BrowserDetailMode.History;
        await WaitUntilAsync(() =>
            source.Calls == expectedCalls
            && vm.History is { IsLoading: true, Entries.Count: 0, IsOpen: true });
        return script;
    }

    private static InlineUiTimer HistoryTimer(TestDependencies deps) =>
        Assert.Single(deps.Ui.Timers, timer => timer.Interval == TimeSpan.FromSeconds(2));

    private static FileHistoryCommit HistoryCommit(string sha, string subject) =>
        new(
            new Commit(sha, [], "Author", "author@example.com", DateTimeOffset.UnixEpoch, subject),
            "a.txt");

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        Assert.True(condition(), "The condition was not true before the timeout.");
    }

    private sealed class TestDependencies(Func<Task>? optimizeAsync)
    {
        private SyntaxService? _syntax;

        public InlineUiDispatcher Ui { get; } = new();

        public SyntaxService Syntax => _syntax ??= new SyntaxService(Ui, HighlightFixture.CreateLoader(_ => { }), _ => { });

        public DiffDisplayViewModel Diff { get; } = new();

        public RepoBrowserDependencies Create() => new(Ui, Syntax, Diff, optimizeAsync);
    }

    private sealed class Host : IRepoBrowserHost, IDisposable
    {
        public event Action? RefsChanged;

        public event Action? Closed;

        public void Dispose()
        {
            _ = RefsChanged;
            _ = Closed;
        }
    }

    private sealed class ControlledHistorySource
    {
        private readonly object _gate = new();
        private readonly Queue<Script> _scripts = new();
        private readonly List<PathHistoryQuery> _queries = [];

        public int Calls { get; private set; }

        public PathHistoryQuery[] Queries
        {
            get
            {
                lock (_gate)
                {
                    return [.. _queries];
                }
            }
        }

        public Script AddScript()
        {
            var script = new Script();
            lock (_gate)
            {
                _scripts.Enqueue(script);
            }

            return script;
        }

        public IAsyncEnumerable<FileHistoryCommit> Read(PathHistoryQuery query, CancellationToken token)
        {
            Script script;
            lock (_gate)
            {
                Calls++;
                _queries.Add(query);
                if (_scripts.Count == 0)
                {
                    throw new InvalidOperationException("No script queued.");
                }

                script = _scripts.Dequeue();
            }

            return ReadCore(script, token);
        }

        private static async IAsyncEnumerable<FileHistoryCommit> ReadCore(
            Script script,
            [EnumeratorCancellation] CancellationToken token)
        {
            while (true)
            {
                var message = await script.ReadAsync(token).ConfigureAwait(false);
                if (message.IsEnd)
                {
                    yield break;
                }

                if (message.Error is not null)
                {
                    throw message.Error;
                }

                yield return message.Commit!;
            }
        }
    }

    private sealed class Script
    {
        private readonly Channel<HistoryMessage> _channel = Channel.CreateUnbounded<HistoryMessage>();

        public void Emit(FileHistoryCommit commit) => _channel.Writer.TryWrite(HistoryMessage.Item(commit));

        public void Complete() => _channel.Writer.TryWrite(HistoryMessage.Completed());

        public void Fail(Exception exception) => _channel.Writer.TryWrite(HistoryMessage.Failure(exception));

        public ValueTask<HistoryMessage> ReadAsync(CancellationToken token) =>
            _channel.Reader.ReadAsync(token);
    }

    private sealed record HistoryMessage(FileHistoryCommit? Commit, Exception? Error, bool IsEnd)
    {
        public static HistoryMessage Item(FileHistoryCommit commit) => new(commit, null, false);

        public static HistoryMessage Failure(Exception error) => new(null, error, false);

        public static HistoryMessage Completed() => new(null, null, true);
    }
}
