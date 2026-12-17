using System.Collections;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Core.Spike;

namespace Woodpile.App.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    [ObservableProperty]
    private string _status = "Starting...";

    [ObservableProperty]
    private string _metrics = string.Empty;

    [ObservableProperty]
    private IList? _historyItems;

    public async Task LoadAsync()
    {
        var repoPath = Environment.GetEnvironmentVariable("WOODPILE_TEST_REPO");
        if (string.IsNullOrWhiteSpace(repoPath) || !Directory.Exists(repoPath))
        {
            Status = "Set WOODPILE_TEST_REPO to a git repository path.";
            return;
        }

        Status = $"Repository: {repoPath}";
        Metrics = "Loading history...";

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var baselineManagedBytes = GC.GetTotalMemory(true);

        var store = new CompactCommitStore();
        var source = new HistoryItemsSource(store);
        var loader = new HistoryLoader();

        try
        {
            var result = await Task.Run(() => loader.LoadAsync(
                repoPath,
                store,
                firstBatchMs => Dispatcher.UIThread.Post(() =>
                {
                    HistoryItems = SnapshotFirstBatch(store);
                    Metrics = $"First {HistoryLoader.FirstBatchSize}: {firstBatchMs} ms | loading...";
                })));

            HistoryItems = source;

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var managedBytes = GC.GetTotalMemory(false);
            var deltaMb = (managedBytes - baselineManagedBytes) / (1024.0 * 1024.0);
            var managedMb = managedBytes / (1024.0 * 1024.0);
            var workingSetMb = Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);
            var firstBatchText = result.FirstBatchMs >= 0 ? $"{result.FirstBatchMs} ms" : "n/a";

            Metrics =
                $"First {HistoryLoader.FirstBatchSize}: {firstBatchText} | All: {result.LogMs} ms | " +
                $"Commits: {result.CommitCount:N0} | git status: {result.StatusMs} ms (exit {result.StatusExitCode})\n" +
                $"Managed: {managedMb:F1} MB (+{deltaMb:F1} MB) | Working set: {workingSetMb:F1} MB";
        }
        catch (Exception exception)
        {
            Status = $"Failed to load history: {exception.Message}";
        }
    }

    private static IList SnapshotFirstBatch(CompactCommitStore store)
    {
        var count = Math.Min(store.Count, HistoryLoader.FirstBatchSize);
        var rows = new List<HistoryRow>(count);
        for (var i = 0; i < count; i++)
        {
            rows.Add(new HistoryRow(
                store.GetSubject(i),
                store.GetAuthor(i),
                store.GetDateText(i),
                store.GetShortSha(i)));
        }

        return rows;
    }
}
