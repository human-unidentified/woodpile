using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;

namespace Woodpile.App.ViewModels;

/// <summary>The history of one path and the diff of the selected commits.</summary>
public sealed partial class FileHistoryViewModel : ViewModelBase, IDisposable
{
    private readonly RepoSession _session;
    private readonly IUiDispatcher _ui;
    private readonly SyntaxService _syntax;
    private readonly FileLog? _fileLog;
    private readonly Func<bool> _isCovered;
    private CancellationTokenSource? _historyCancellation;
    private CancellationTokenSource? _diffCancellation;
    private string _path = string.Empty;
    private IReadOnlyList<FileHistoryEntry> _selection = [];
    private DiffWhitespace _whitespace;
    private StaleContentTimer? _staleDiff;
    private bool _disposed;

    [ObservableProperty]
    private ObservableCollection<FileHistoryEntry> _entries = [];

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _header = "History";

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private string _diffHeader = "Select a commit";

    [ObservableProperty]
    private IReadOnlyList<DiffLine>? _diffLines;

    // Changes together with the lines of the diff.
    [ObservableProperty]
    private string? _diffHiddenNotice;

    [ObservableProperty]
    private FileHistoryEntry? _selectedEntry;

    /// <param name="isCovered">True while another view hides the diff.</param>
    public FileHistoryViewModel(
        RepoSession session,
        IUiDispatcher ui,
        SyntaxService syntax,
        FileLog? fileLog,
        Func<bool> isCovered)
    {
        _session = session;
        _ui = ui;
        _syntax = syntax;
        _fileLog = fileLog;
        _isCovered = isCovered;
    }

    /// <summary>The diff can still be the one of an older selection.</summary>
    public bool IsDiffOutdated { get; private set; }

    public DiffWhitespace Whitespace
    {
        get => _whitespace;
        set
        {
            if (_whitespace == value)
            {
                return;
            }

            _whitespace = value;
            if (IsOpen && _selection.Count > 0)
            {
                _ui.Observe(ShowSelectionAsync(_selection), "Load file history diff");
            }
        }
    }

    public async Task OpenAsync(string path)
    {
        if (_disposed)
        {
            return;
        }

        CancellationSources.CancelAndDispose(ref _historyCancellation);
        CancellationSources.CancelAndDispose(ref _diffCancellation);

        _path = path;
        Header = $"History: {path}";
        Summary = "Loading...";
        ShowDiff("Select a commit", null);
        Entries = [];
        SelectedEntry = null;
        IsOpen = true;

        var cancellation = new CancellationTokenSource();
        _historyCancellation = cancellation;
        var token = cancellation.Token;
        try
        {
            var entries = new List<FileHistoryEntry>();
            await foreach (var item in new FileHistoryOps(_session.Runner)
                               .ReadHistoryAsync(_session.RepoPath, path, token)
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
                if (token.IsCancellationRequested || !IsOpen || !string.Equals(_path, path, StringComparison.Ordinal))
                {
                    return;
                }

                Entries = new ObservableCollection<FileHistoryEntry>(entries);
                Summary = entries.Count == 1 ? "1 commit" : $"{entries.Count:N0} commits";
                if (entries.Count > 0)
                {
                    SelectedEntry = entries[0];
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
                    Summary = UiErrors.Failed(_fileLog, "Could not load the file history. Try again.", exception);
                }
            });
        }
    }

    public async Task ShowSelectionAsync(IReadOnlyList<FileHistoryEntry> selected)
    {
        if (_disposed)
        {
            return;
        }

        CancellationSources.CancelAndDispose(ref _diffCancellation);
        _selection = [.. selected];
        if (!IsOpen)
        {
            DiffLines = null;
            return;
        }

        if (selected.Count == 0)
        {
            ShowDiff("Select a commit", null);
            return;
        }

        if (selected.Count > 2)
        {
            ShowDiff("Select one commit for diff or two commits to compare", null);
            return;
        }

        _staleDiff ??= new StaleContentTimer(_ui, () => DiffLines = null);
        if (DiffLines is { Count: > 0 })
        {
            IsDiffOutdated = true;
        }
        else
        {
            // With nothing old on screen, this click gets its own limit,
            // unless that limit still runs: a quick step keeps it.
            DiffLines = null;
            if (_staleDiff is not { IsRunning: true })
            {
                _staleDiff.Stop();
            }
        }

        _staleDiff.Start();

        var cancellation = new CancellationTokenSource();
        _diffCancellation = cancellation;
        var token = cancellation.Token;
        try
        {
            var operations = new FileHistoryOps(_session.Runner);
            string header;
            Func<DiffWhitespace, Task<IReadOnlyList<DiffFile>>> read;
            if (selected.Count == 1)
            {
                var entry = selected[0];
                header = $"{entry.ShortSha}  {entry.Subject}";
                read = mode => operations.ReadCommitDiffAsync(_session.RepoPath, entry.Sha, entry.Path, entry.OldPath, mode, token);
            }
            else
            {
                var ordered = selected
                    .OrderByDescending(entry => Entries.IndexOf(entry))
                    .ToList();
                header = $"{ordered[0].ShortSha} to {ordered[1].ShortSha}";
                var oldPath = string.Equals(ordered[0].Path, ordered[1].Path, StringComparison.Ordinal)
                    ? null
                    : ordered[0].Path;
                read = mode => operations.ReadComparisonDiffAsync(_session.RepoPath, ordered[0].Sha, ordered[1].Sha, ordered[1].Path, oldPath, mode, token);
            }

            var (files, hidden) = await WhitespaceDiff.ReadAsync(_whitespace, read);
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
                    ShowDiff($"{header} (binary file)", []);
                    return;
                }

                if (hidden)
                {
                    ShowDiff(header, lines, WhitespaceDiff.NoticeFor(files.FirstOrDefault(file => file.ChangesMode)));
                    return;
                }

                var source = SyntaxFileSource.FromBlobs(files.Count == 1 ? files[0] : null);
                var deadline = _staleDiff?.LimitFor(token) ?? Task.CompletedTask;
                ShowDiff(
                    header,
                    lines.Count > 0
                        ? await _syntax.ColorAsync(
                            new SyntaxRepository(_session.RepoPath, _session.Runner), IsOpen && !_isCovered(), deadline, lines, [source], token)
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
                    ShowDiff(UiErrors.Failed(_fileLog, "Could not load the diff. Try again.", exception), []);
                }
            });
        }
    }

    public void Close()
    {
        CancellationSources.CancelAndDispose(ref _historyCancellation);
        CancellationSources.CancelAndDispose(ref _diffCancellation);
        Entries = [];
        SelectedEntry = null;
        ShowDiff("Select a commit", null);
        IsOpen = false;
    }

    // The header and the lines always change together.
    private void ShowDiff(string header, IReadOnlyList<DiffLine>? lines, string? hiddenNotice = null)
    {
        _staleDiff?.Stop();
        IsDiffOutdated = false;

        // Another diff starts at its top, and empty lines move the view there.
        if (!string.Equals(DiffHeader, header, StringComparison.Ordinal))
        {
            DiffLines = null;
        }

        DiffHeader = header;
        DiffHiddenNotice = hiddenNotice;
        DiffLines = lines;
    }

    public void Dispose()
    {
        _disposed = true;
        _staleDiff?.Stop();
        CancellationSources.CancelAndDispose(ref _historyCancellation);
        CancellationSources.CancelAndDispose(ref _diffCancellation);
    }
}
