using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Core.Git;
using Woodpile.Core.Graph;
using Woodpile.Core.Model;
using Woodpile.Core.Ops;
using Woodpile.Core.Spike;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel : ViewModelBase
{
    private const int BatchSize = 500;
    private CancellationTokenSource? _historyCancellation;

    public RepoTabViewModel(RepoSession session)
    {
        Session = session;
        var trimmed = session.RepoPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        Title = string.IsNullOrEmpty(name) ? session.RepoPath : name;
    }

    public RepoSession Session { get; }

    public string Title { get; }

    public string RepoPath => Session.RepoPath;

    [ObservableProperty]
    private string _branchName = string.Empty;

    [ObservableProperty]
    private string _upstream = string.Empty;

    [ObservableProperty]
    private int _ahead;

    [ObservableProperty]
    private int _behind;

    [ObservableProperty]
    private string _changesSummary = "0 changed files";

    [ObservableProperty]
    private System.Collections.IList? _historyItems;

    [ObservableProperty]
    private string _historySummary = "Loading history...";

    public async Task LoadHistoryAsync()
    {
        _historyCancellation?.Cancel();
        _historyCancellation?.Dispose();
        var cancellation = new CancellationTokenSource();
        _historyCancellation = cancellation;
        var token = cancellation.Token;

        var store = new CompactCommitStore();
        try
        {
            var head = await TryReadHeadAsync(token).ConfigureAwait(false);
            var source = new HistoryItemsSource(store, head?.Sha);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested)
                {
                    HistoryItems = source;
                    HistorySummary = "Loading history...";
                }
            });

            var layout = new GraphLayout();
            var batchCommits = new List<Commit>(BatchSize);
            var batchRows = new List<GraphRow>(BatchSize);

            await foreach (var commit in Session.ReadHistoryAsync(HistoryScope.AllBranches, token).ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                batchCommits.Add(commit);
                batchRows.Add(layout.AddCommit(commit));

                if (batchCommits.Count >= BatchSize)
                {
                    var commitsToAdd = batchCommits;
                    var rowsToAdd = batchRows;
                    batchCommits = new List<Commit>(BatchSize);
                    batchRows = new List<GraphRow>(BatchSize);
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (token.IsCancellationRequested)
                        {
                            return;
                        }

                        source.AddBatch(commitsToAdd, rowsToAdd);
                        HistorySummary = $"{source.Count:N0} commits";
                    });
                }
            }

            if (batchCommits.Count > 0)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    source.AddBatch(batchCommits, batchRows);
                    HistorySummary = $"{source.Count:N0} commits";
                });
            }

            if (!token.IsCancellationRequested)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    HistorySummary = source.Count == 1 ? "1 commit" : $"{source.Count:N0} commits";
                });
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested)
                {
                    HistorySummary = $"History unavailable: {exception.Message}";
                }
            });
        }
        catch (Exception exception)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested)
                {
                    HistorySummary = $"History unavailable: {exception.Message}";
                }
            });
        }
    }

    public void CancelHistoryLoad()
    {
        _historyCancellation?.Cancel();
        _historyCancellation?.Dispose();
        _historyCancellation = null;
    }

    private async Task<HeadInfo?> TryReadHeadAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await Session.ReadHeadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (GitException)
        {
            return null;
        }
    }
}
