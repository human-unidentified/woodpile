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
        FileHistoryDiffHeader = "Select a commit";
        FileHistoryDiffLines = null;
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
                    FileHistorySummary = UiErrors.Failed("Could not load the file history. Try again.", exception);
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
        FileHistoryDiffLines = null;
        if (!IsFileHistoryView)
        {
            return;
        }

        if (selected.Count == 0)
        {
            FileHistoryDiffHeader = "Select a commit";
            return;
        }

        if (selected.Count > 2)
        {
            FileHistoryDiffHeader = "Select one commit for diff or two commits to compare";
            return;
        }

        var cancellation = new CancellationTokenSource();
        _fileHistoryDiffCancellation = cancellation;
        var token = cancellation.Token;
        try
        {
            var operations = new FileHistoryOps(Session.Runner);
            string header;
            IReadOnlyList<DiffFile> files;
            if (selected.Count == 1)
            {
                var entry = selected[0];
                header = $"{entry.ShortSha}  {entry.Subject}";
                files = await operations.ReadCommitDiffAsync(RepoPath, entry.Sha, entry.Path, entry.OldPath, token);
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
                files = await operations.ReadComparisonDiffAsync(RepoPath, ordered[0].Sha, ordered[1].Sha, ordered[1].Path, oldPath, token);
            }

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

                if (file.IsRenamed && file.Hunks.Count == 0)
                {
                    lines.Add(new DiffLine(DiffLineKind.Context, null, null, $"Renamed from {file.OldPath}. No content changes."));
                    continue;
                }

                foreach (var hunk in file.Hunks)
                {
                    lines.AddRange(hunk.Lines);
                }
            }

            await _ui.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                if (isBinary)
                {
                    FileHistoryDiffHeader = $"{header} (binary file)";
                    FileHistoryDiffLines = [];
                    return;
                }

                FileHistoryDiffHeader = header;
                FileHistoryDiffLines = lines.Count > 0
                    ? _syntax.Attach(SyntaxRepository, lines, [SyntaxFileSource.FromBlobs(files.Count == 1 ? files[0] : null)])
                    : [new DiffLine(DiffLineKind.Context, null, null, "No changes for this file.")];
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
                    FileHistoryDiffHeader = UiErrors.Failed("Could not load the diff. Try again.", exception);
                    FileHistoryDiffLines = [];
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
        FileHistoryDiffLines = null;
        FileHistoryDiffHeader = "Select a commit";
        IsFileHistoryView = false;
    }
}
