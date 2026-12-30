using System.Diagnostics;
using Woodpile.App.ViewModels;
using Woodpile.Git.Running;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class FileSearchDuringIndexBuildGitTests
{
    [Fact]
    public Task SelectedCommit_ComesBack_WhenTheFileListIsReady() => UiThread.Run(async () =>
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one");
        repo.Commit("First");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("b.txt", "two");
        repo.Commit("Second");
        var ui = new InlineUiDispatcher { HoldPosts = true };
        var runner = new GitRunner(repo.Runner.ExecutablePath);
        using var tab = await TestTab.OpenAsync(repo, ui, runner: runner);
        await tab.LoadHistoryAsync();
        await tab.SelectCommitByShaAsync(first);
        await ui.WaitForObservedAsync();
        Assert.Equal(first, tab.CommitDetails.SelectedCommit?.Sha);

        // The build of the file list is posted. Its git command waits, so the first search finds an empty list.
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.StartGate = gate.Task;
        ui.RunPosted();
        tab.SearchText = "file:a.txt";
        await ui.WaitForObservedAsync();
        Assert.Equal("Found 0 (incomplete)", tab.HistorySummary);

        gate.SetResult();
        var watch = Stopwatch.StartNew();
        while (tab.HistorySummary != "Found 1")
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), tab.HistorySummary);
            await Task.Delay(10);
        }

        Assert.Equal(first, tab.CommitDetails.SelectedCommit?.Sha);
    });
}
