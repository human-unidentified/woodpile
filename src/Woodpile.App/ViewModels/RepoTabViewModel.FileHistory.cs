using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    [ObservableProperty]
    private ObservableCollection<FileHistoryEntry> _fileHistoryEntries = [];

    [ObservableProperty]
    private bool _isFileHistoryView;

    [ObservableProperty]
    private string _fileHistoryHeader = "History";

    [ObservableProperty]
    private string _fileHistorySummary = string.Empty;

    [ObservableProperty]
    private string _fileHistoryDiffHeader = "Select a commit";

    [ObservableProperty]
    private IReadOnlyList<DiffLine>? _fileHistoryDiffLines;

    [ObservableProperty]
    private FileHistoryEntry? _selectedFileHistoryEntry;

    private StaleContentTimer? _staleFileHistoryDiff;
    private bool _isFileHistoryDiffStale;

    public async Task OpenFileHistoryAsync(string path)
    {
        if (_disposed)
        {
            return;
        }

        CancelAndDispose(ref _fileHistoryCancellation);
        CancelAndDispose(ref _fileHistoryDiffCancellation);

        _fileHistoryPath = path;
        FileHistoryHeader = $"History: {path}";
        FileHistorySummary = "Loading...";
        ShowFileHistoryDiff("Select a commit", null);
        FileHistoryEntries = [];
        SelectedFileHistoryEntry = null;
        IsFileHistoryView = true;

        var cancellation = new CancellationTokenSource();
        _fileHistoryCancellation = cancellation;
        var token = cancellation.Token;
        try
        {
            var entries = new List<FileHistoryEntry>();
            await foreach (var item in new FileHistoryOps(Session.Runner)
                               .ReadHistoryAsync(RepoPath, path, token)
                               .ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                var commit = item.Commit;
                var shortSha = commit.Sha.Length > 7 ? commit.Sha[..7] : commit.Sha;
                entries.Add(new FileHistoryEntry(
                    commit.Sha,
                    shortSha,
                    commit.Subject,
                    commit.AuthorName,
                    RelativeDateFormatter.Format(commit.AuthorDate, DateTimeOffset.Now),
                    commit.AuthorDate,
                    item.Path,
                    item.OldPath));
            }

            await _ui.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested || !IsFileHistoryView || !string.Equals(_fileHistoryPath, path, StringComparison.Ordinal))
                {
                    return;
                }

                FileHistoryEntries = new ObservableCollection<FileHistoryEntry>(entries);
                FileHistorySummary = entries.Count == 1 ? "1 commit" : $"{entries.Count:N0} commits";
                if (entries.Count > 0)
                {
                    SelectedFileHistoryEntry = entries[0];
                }
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            await _ui.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested)
                {
                    FileHistorySummary = UiErrors.Failed(_fileLog, "Could not load the file history. Try again.", exception);
                }
            });
        }
    }

    public async Task ShowFileHistorySelectionAsync(IReadOnlyList<FileHistoryEntry> selected)
    {
        if (_disposed)
        {
            return;
        }

        CancelAndDispose(ref _fileHistoryDiffCancellation);
        _fileHistorySelection = [.. selected];
        if (!IsFileHistoryView)
        {
            FileHistoryDiffLines = null;
            return;
        }

        if (selected.Count == 0)
        {
            ShowFileHistoryDiff("Select a commit", null);
            return;
        }

        if (selected.Count > 2)
        {
            ShowFileHistoryDiff("Select one commit for diff or two commits to compare", null);
            return;
        }

        _staleFileHistoryDiff ??= new StaleContentTimer(_ui, () => FileHistoryDiffLines = null);
        if (FileHistoryDiffLines is { Count: > 0 })
        {
            _isFileHistoryDiffStale = true;
        }
        else
        {
            // With nothing old on screen, this click gets its own limit,
            // unless that limit still runs: a quick step keeps it.
            FileHistoryDiffLines = null;
            if (_staleFileHistoryDiff is not { IsRunning: true })
            {
                _staleFileHistoryDiff.Stop();
            }
        }

        _staleFileHistoryDiff.Start();

        var cancellation = new CancellationTokenSource();
        _fileHistoryDiffCancellation = cancellation;
        var token = cancellation.Token;
        try
        {
            var operations = new FileHistoryOps(Session.Runner);
            string header;
            Func<DiffWhitespace, Task<IReadOnlyList<DiffFile>>> read;
            if (selected.Count == 1)
            {
                var entry = selected[0];
                header = $"{entry.ShortSha}  {entry.Subject}";
                read = mode => operations.ReadCommitDiffAsync(RepoPath, entry.Sha, entry.Path, entry.OldPath, mode, token);
            }
            else
            {
                var ordered = selected
                    .OrderByDescending(entry => FileHistoryEntries.IndexOf(entry))
                    .ToList();
                header = $"{ordered[0].ShortSha} to {ordered[1].ShortSha}";
                var oldPath = string.Equals(ordered[0].Path, ordered[1].Path, StringComparison.Ordinal)
                    ? null
                    : ordered[0].Path;
                read = mode => operations.ReadComparisonDiffAsync(RepoPath, ordered[0].Sha, ordered[1].Sha, ordered[1].Path, oldPath, mode, token);
            }

            var (files, hidden) = await WhitespaceDiff.ReadAsync(_diffWhitespace, read);
            token.ThrowIfCancellationRequested();
            var lines = new List<DiffLine>();
            var isBinary = false;
            foreach (var file in files)
            {
                if (file.IsBinary)
                {
                    isBinary = true;
                    break;
                }

                if (file.IsRenamed && (hidden || file.Hunks.Count == 0))
                {
                    lines.Add(WhitespaceDiff.RenamedLine(file.OldPath, hidden));
                }
                else if (!hidden)
                {
                    foreach (var hunk in file.Hunks)
                    {
                        lines.AddRange(hunk.Lines);
                    }
                }
            }

            await _ui.InvokeAsync(async () =>
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                if (isBinary)
                {
                    ShowFileHistoryDiff($"{header} (binary file)", []);
                    return;
                }

                if (hidden)
                {
                    ShowFileHistoryDiff(header, lines, WhitespaceDiff.NoticeFor(files.FirstOrDefault(file => file.ChangesMode)));
                    return;
                }

                var source = SyntaxFileSource.FromBlobs(files.Count == 1 ? files[0] : null);
                var deadline = ColorDeadline(_staleFileHistoryDiff, token);
                ShowFileHistoryDiff(
                    header,
                    lines.Count > 0
                        ? await WithColorsAsync(IsFileHistoryDiffOnScreen, deadline, lines, [source], token)
                        : [new DiffLine(DiffLineKind.Context, null, null, "No changes for this file.")]);
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            await _ui.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested)
                {
                    ShowFileHistoryDiff(UiErrors.Failed(_fileLog, "Could not load the diff. Try again.", exception), []);
                }
            });
        }
    }

    public void CloseFileHistory()
    {
        CancelAndDispose(ref _fileHistoryCancellation);
        CancelAndDispose(ref _fileHistoryDiffCancellation);
        FileHistoryEntries = [];
        SelectedFileHistoryEntry = null;
        ShowFileHistoryDiff("Select a commit", null);
        IsFileHistoryView = false;
    }

    // The header and the lines always change together.
    private void ShowFileHistoryDiff(string header, IReadOnlyList<DiffLine>? lines, string? hiddenNotice = null)
    {
        _staleFileHistoryDiff?.Stop();
        _isFileHistoryDiffStale = false;

        // Another diff starts at its top, and empty lines move the view there.
        if (!string.Equals(FileHistoryDiffHeader, header, StringComparison.Ordinal))
        {
            FileHistoryDiffLines = null;
        }

        FileHistoryDiffHeader = header;
        FileHistoryDiffHiddenNotice = hiddenNotice;
        FileHistoryDiffLines = lines;
    }
}
