using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;

namespace Woodpile.App.ViewModels;

public sealed partial class CommitDetailsViewModel : ViewModelBase, IDisposable
{
    private const int MultiFileMaxFiles = 50;
    private const int MultiFileMaxLines = 20000;

    private readonly RepoSession _session;
    private readonly IUiDispatcher _ui;
    private readonly SyntaxService _syntax;
    private readonly FileLog? _fileLog;
    private readonly Action<string?> _updateSelectedCommitMarks;
    private readonly Action _cancelEligibility;
    private readonly Action _resetEligibility;
    private readonly Action<HistoryRow> _startEligibilityCheck;
    private readonly Func<bool> _isOnScreen;
    private readonly Func<bool> _filesAsTree;
    private readonly Func<DiffWhitespace> _whitespace;
    private CancellationTokenSource? _detailsCancellation;
    private CancellationTokenSource? _fileDiffCancellation;
    private string? _selectedSha;
    private bool _disposed;

    public CommitDetailsViewModel(
        RepoSession session,
        IUiDispatcher ui,
        SyntaxService syntax,
        FileLog? fileLog,
        Action<string?> updateSelectedCommitMarks,
        Action cancelEligibility,
        Action resetEligibility,
        Action<HistoryRow> startEligibilityCheck,
        Func<bool> isOnScreen,
        Func<bool> filesAsTree,
        Func<DiffWhitespace> whitespace)
    {
        _session = session;
        _ui = ui;
        _syntax = syntax;
        _fileLog = fileLog;
        _updateSelectedCommitMarks = updateSelectedCommitMarks;
        _cancelEligibility = cancelEligibility;
        _resetEligibility = resetEligibility;
        _startEligibilityCheck = startEligibilityCheck;
        _isOnScreen = isOnScreen;
        _filesAsTree = filesAsTree;
        _whitespace = whitespace;
    }

    private SyntaxRepository SyntaxRepository => new(_session.RepoPath, _session.Runner);

    private static Task ColorDeadline(StaleContentTimer? limit, CancellationToken load) =>
        limit?.LimitFor(load) ?? Task.CompletedTask;

    private Task<IReadOnlyList<DiffLine>> WithColorsAsync(
        bool onScreen,
        Task deadline,
        IReadOnlyList<DiffLine> lines,
        IReadOnlyList<SyntaxFileSource?> files,
        CancellationToken token) =>
        _syntax.ColorAsync(SyntaxRepository, onScreen, deadline, lines, files, token);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelDetails();
        _staleDetails?.Stop();
        CancelFileDiff();
    }

    private static void CancelAndDispose(ref CancellationTokenSource? cancellation) =>
        CancellationSources.CancelAndDispose(ref cancellation);

    internal void CancelDetails() => CancellationSources.CancelAndDispose(ref _detailsCancellation);

    internal void CancelFileDiff() => CancellationSources.CancelAndDispose(ref _fileDiffCancellation);

    internal bool IsDiffStale => _isDiffStale;

    internal string? SelectedSha => _selectedSha;

    internal string? ComparisonFromSha => _comparisonFromSha;

    internal string? ComparisonToSha => _comparisonToSha;

    public LargeDiffState LargeDiff { get; } = new();

    [ObservableProperty]
    private IReadOnlyList<ImageComparison>? _diffImages;

    internal void ReloadDiff()
    {
        if (_selectedCommitFiles.Count > 0)
        {
            _ui.Observe(LoadCommitFilesDiffAsync(_selectedCommitFiles), "Load commit diff");
        }
    }

    [ObservableProperty]
    private ObservableCollection<CommitFileItem> _commitFiles = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CommitParentsLabel))]
    [NotifyPropertyChangedFor(nameof(CommitParentsTooltip))]
    private ObservableCollection<SidebarRefItem> _commitParents = [];

    // The row has one line, so the count and the tooltip name the parents that do not fit.
    public string CommitParentsLabel => CommitParents.Count > 1 ? $"Parents ({CommitParents.Count}):" : "Parents:";

    public string? CommitParentsTooltip =>
        CommitParents.Count > 1 ? string.Join(Environment.NewLine, CommitParents.Select(parent => parent.Label)) : null;

    public string CommitFullMessage { get; private set; } = string.Empty;

    private const int FastSelectionMs = 150;
    private const int FastSelectionPauseMs = 100;
    private long _lastDetailsLoadAt = -FastSelectionMs;

    // The files, body and diff of the previous commit stay on screen for a short time, so the panel does not blink.
    [ObservableProperty]
    private bool _isCommitFilesStale;

    private bool _isDiffStale;
    private string? _nextDiffHeader;
    private bool _keepCommitDetails;
    private StaleContentTimer? _staleDetails;
    private bool _isAutomaticFileSelection;

    private StaleContentTimer StaleDetails => _staleDetails ??= new StaleContentTimer(_ui, ClearStaleContent);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCommitMeta))]
    [NotifyPropertyChangedFor(nameof(ShowDetailsPlaceholder))]
    private HistoryRow? _selectedCommit;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCommitMeta))]
    [NotifyPropertyChangedFor(nameof(ShowDetailsPlaceholder))]
    private bool _isComparingCommits;

    /// <summary>The user chose a commit in the History list, not a reload or a jump to a commit.</summary>
    public event Action? CommitManuallySelected;

    public bool ShowCommitMeta => SelectedCommit is not null && !IsComparingCommits;

    public bool ShowDetailsPlaceholder => SelectedCommit is null && !IsComparingCommits;

    private string? _comparisonFromSha;
    private string? _comparisonToSha;

    internal const string BlameTip = "Show who changed each line of the file. Shortcut: Ctrl+Shift+A";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanBlameSelectedFile), nameof(BlameToolTip))]
    private CommitFileItem? _selectedCommitFile;

    public bool CanBlameSelectedFile => BlameReason is null;

    public string BlameToolTip => BlameReason ?? BlameTip;

    private string? BlameReason => SelectedCommitFile is { } file
        ? BlameTargetRule.For(file, string.Empty, IsComparingCommits).Reason
        : "Select one file to blame.";

    [ObservableProperty]
    private string _commitSubject = "Select a commit";

    [ObservableProperty]
    private string _commitMeta = string.Empty;

    [ObservableProperty]
    private string _commitBody = string.Empty;

    [ObservableProperty]
    private string _diffHeader = "Select a file";

    [ObservableProperty]
    private IReadOnlyList<DiffLine>? _diffLines;

    [ObservableProperty]
    private string? _diffHiddenNotice;

    partial void OnSelectedCommitChanged(HistoryRow? value)
    {
        _updateSelectedCommitMarks(value?.Sha);
        if (IsComparingCommits || _keepCommitDetails)
        {
            return;
        }

        _ui.Observe(LoadCommitDetailsAsync(value), "Load commit details");
    }

    /// <summary>True while a history reload selects a commit. The list does not scroll to it.</summary>
    public bool IsRestoringSelection { get; private set; }

    /// <summary>Selects the row that a history reload made for a commit. When its details are shown, they stay.</summary>
    internal void SelectReloadedCommit(HistoryRow row)
    {
        _keepCommitDetails = SelectedCommit is not null
            && _detailsCancellation is not null
            && string.Equals(_selectedSha, row.Sha, StringComparison.Ordinal);
        IsRestoringSelection = true;
        try
        {
            SelectedCommit = row;
            if (_keepCommitDetails)
            {
                _cancelEligibility();
                _startEligibilityCheck(row);
            }
        }
        finally
        {
            _keepCommitDetails = false;
            IsRestoringSelection = false;
        }
    }

    private async Task<string> FormatCommitBinaryMessageAsync(
        string sha,
        string? comparisonFrom,
        string? comparisonTo,
        CommitFileItem file,
        DiffFile diffFile,
        CancellationToken cancellationToken)
    {
        long? size = null;
        var newPath = diffFile.NewPath.Length > 0 ? diffFile.NewPath : file.Path;
        var oldPath = diffFile.OldPath.Length > 0 ? diffFile.OldPath : file.OldPath ?? file.Path;
        if (comparisonFrom is not null && comparisonTo is not null)
        {
            if (!diffFile.IsDeletedFile)
            {
                size = await TryReadBlobSizeAsync($"{comparisonTo}:{newPath}", cancellationToken);
            }

            if (size is null)
            {
                size = await TryReadBlobSizeAsync($"{comparisonFrom}:{oldPath}", cancellationToken);
            }
        }
        else
        {
            if (!diffFile.IsDeletedFile)
            {
                size = await TryReadBlobSizeAsync($"{sha}:{newPath}", cancellationToken);
            }

            if (size is null)
            {
                size = await TryReadBlobSizeAsync($"{sha}^:{oldPath}", cancellationToken);
            }
        }

        return FormatBinarySize(size);
    }

    internal void ResetCommitComparison()
    {
        if (!IsComparingCommits && _comparisonFromSha is null && _comparisonToSha is null)
        {
            return;
        }

        IsComparingCommits = false;
        _comparisonFromSha = null;
        _comparisonToSha = null;
        CancelAndDispose(ref _detailsCancellation);
        CancelAndDispose(ref _fileDiffCancellation);
        _cancelEligibility();
        _resetEligibility();
        CommitParents = [];
        ClearCommitContent();
        CommitMeta = string.Empty;
        CommitSubject = "Select a commit";
    }

    private void ClearCommitContent()
    {
        _staleDetails?.Stop();
        ClearCommitFiles();
        IsCommitFilesStale = false;
        _selectedCommitFiles = [];
        CommitBody = string.Empty;
        ShowDiff("Select a file", null);
    }

    private void KeepCommitContentUntilReplaced()
    {
        _selectedCommitFiles = [];
        IsCommitFilesStale = CommitFiles.Count > 0 || CommitBody.Length > 0;
        _isDiffStale = DiffLines is not null;
        _nextDiffHeader = null;

        // With nothing old on screen, this click gets its own limit.
        // A limit that still runs is kept: a quick step must not extend it.
        if (!IsCommitFilesStale && !_isDiffStale && _staleDetails is not { IsRunning: true })
        {
            _staleDetails?.Stop();
        }

        StaleDetails.Start();
    }

    // Keeps the diff of the previous file until the new one can show.
    private void KeepDiffUntilReplaced(string header)
    {
        _isDiffStale = DiffLines is { Count: > 0 };
        _nextDiffHeader = header;
        if (!_isDiffStale)
        {
            ShowDiff(header, null);
        }

        // The first file of a commit belongs to the click on the commit, also when that limit ended.
        if (_isAutomaticFileSelection)
        {
            return;
        }

        // A quick step from an empty pane keeps the limit of the previous click.
        if (!_isDiffStale && _staleDetails is not { IsRunning: true })
        {
            _staleDetails?.Stop();
        }

        StaleDetails.Start();
    }

    private void ClearStaleContent()
    {
        if (IsCommitFilesStale)
        {
            ClearCommitFiles();
            CommitBody = string.Empty;
            IsCommitFilesStale = false;
        }

        if (_isDiffStale)
        {
            ShowDiff(_nextDiffHeader ?? SelectedCommitFile?.DisplayPath ?? "Select a file", null);
        }
    }

    private void ShowDiff(
        string header,
        IReadOnlyList<DiffLine>? lines,
        string? hiddenNotice = null,
        string? largeNotice = null,
        IReadOnlyList<ImageComparison>? images = null)
    {
        // Another diff starts at its top, and empty lines move the view there.
        if (!string.Equals(DiffHeader, header, StringComparison.Ordinal))
        {
            DiffLines = null;
            DiffImages = null;
        }

        DiffHeader = header;
        DiffHiddenNotice = hiddenNotice;
        DiffLines = lines;
        DiffImages = images;
        LargeDiff.Notice = largeNotice;
        _isDiffStale = false;

        // With no lines, the diff of this click can still come, so its limit goes on.
        if (lines is not null && !IsCommitFilesStale)
        {
            _staleDetails?.Stop();
        }
    }

    public async Task ShowCommitComparisonAsync(HistoryRow older, HistoryRow newer)
    {
        if (_disposed)
        {
            return;
        }

        CancelAndDispose(ref _detailsCancellation);
        CancelAndDispose(ref _fileDiffCancellation);
        _cancelEligibility();

        CommitManuallySelected?.Invoke();
        IsComparingCommits = true;
        CommitFullMessage = string.Empty;
        _comparisonFromSha = older.Sha;
        _comparisonToSha = newer.Sha;
        _resetEligibility();
        CommitParents = [];
        KeepCommitContentUntilReplaced();
        CommitMeta = string.Empty;
        CommitSubject = $"Comparing {older.ShortSha} to {newer.ShortSha}";

        var cancellation = new CancellationTokenSource();
        _detailsCancellation = cancellation;
        var token = cancellation.Token;
        try
        {
            var files = await _session.ReadComparisonFileChangesAsync(older.Sha, newer.Sha, token);
            token.ThrowIfCancellationRequested();
            CommitBody = string.Empty;
            ShowCommitFiles(files);
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            if (!token.IsCancellationRequested)
            {
                ClearCommitContent();
                DiffHeader = UiErrors.Failed(_fileLog, "Could not load the comparison. Try again.", exception);
            }
        }
    }

    public Task ShowSingleCommitAsync(HistoryRow? row)
    {
        CommitManuallySelected?.Invoke();
        IsComparingCommits = false;
        _comparisonFromSha = null;
        _comparisonToSha = null;
        if (!ReferenceEquals(SelectedCommit, row))
        {
            var previous = SelectedCommit;
            SelectedCommit = row;
            if (!Equals(previous, row))
            {
                return Task.CompletedTask;
            }
        }

        return LoadCommitDetailsAsync(row);
    }

    private async Task LoadCommitDetailsAsync(HistoryRow? row)
    {
        if (_disposed)
        {
            return;
        }

        CancelAndDispose(ref _detailsCancellation);
        CancelAndDispose(ref _fileDiffCancellation);
        _cancelEligibility();
        IsComparingCommits = false;
        _comparisonFromSha = null;
        _comparisonToSha = null;
        _selectedSha = row?.Sha;
        CommitFullMessage = string.Empty;

        if (row is null)
        {
            CommitParents = [];
            ClearCommitContent();
            CommitSubject = "Select a commit";
            CommitMeta = string.Empty;
            _resetEligibility();
            return;
        }

        CommitSubject = row.Subject;
        CommitMeta = $"{row.Author} · {row.Date}";
        CommitParents = new ObservableCollection<SidebarRefItem>(row.Parents
            .Select(parentSha => new SidebarRefItem(parentSha[..Math.Min(7, parentSha.Length)], parentSha)));
        KeepCommitContentUntilReplaced();
        _startEligibilityCheck(row);

        var cancellation = new CancellationTokenSource();
        _detailsCancellation = cancellation;
        var token = cancellation.Token;

        try
        {
            // A held arrow key passes many commits. Without the pause each of them starts and kills two git processes.
            var now = Environment.TickCount64;
            var isFastSelection = now - _lastDetailsLoadAt < FastSelectionMs;
            _lastDetailsLoadAt = now;
            if (isFastSelection)
            {
                await Task.Delay(FastSelectionPauseMs, token);
            }

            var bodyTask = _session.ReadBodyAsync(row.Sha, token);
            var filesTask = _session.ReadCommitFileChangesAsync(row.Sha, token);
            var body = await bodyTask;
            var files = await filesTask;
            token.ThrowIfCancellationRequested();

            CommitFullMessage = body;
            if (body.StartsWith(row.Subject, StringComparison.Ordinal))
            {
                body = body[row.Subject.Length..].TrimStart('\r', '\n');
            }

            CommitBody = body;
            ShowCommitFiles(files);
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            if (!token.IsCancellationRequested)
            {
                // Without this a reload keeps the error as the details of the commit.
                CancelAndDispose(ref _detailsCancellation);
                ClearCommitContent();
                DiffHeader = UiErrors.Failed(_fileLog, "Could not load the commit. Try again.", exception);
            }
        }
    }

    private async Task LoadCommitFilesDiffAsync(IReadOnlyList<CommitFileItem> files)
    {
        if (_disposed)
        {
            return;
        }

        CancelAndDispose(ref _fileDiffCancellation);

        var sha = _selectedSha;
        var comparisonFrom = IsComparingCommits ? _comparisonFromSha : null;
        var comparisonTo = IsComparingCommits ? _comparisonToSha : null;
        if (files.Count == 0 || (sha is null && (comparisonFrom is null || comparisonTo is null)))
        {
            _staleDetails?.Stop();
            ShowDiff("Select a file", null);
            return;
        }

        LargeDiff.Begin(
            $"{sha}\n{comparisonFrom}\n{comparisonTo}\n{string.Join('\n', files.Select(file => file.Path))}",
            ReloadDiff);
        if (files.Count == 1)
        {
            await LoadSingleCommitFileDiffAsync(files[0], sha, comparisonFrom, comparisonTo);
            return;
        }

        var header = $"{files.Count} files selected";
        KeepDiffUntilReplaced(header);
        var cancellation = new CancellationTokenSource();
        _fileDiffCancellation = cancellation;
        var token = cancellation.Token;
        try
        {
            var paths = new List<string>();
            // Only the files that fit in the diff: thousands of paths are too long for one git command.
            foreach (var file in files.Take(MultiFileMaxFiles))
            {
                if (!string.IsNullOrEmpty(file.OldPath)
                    && !string.Equals(file.OldPath, file.Path, StringComparison.Ordinal)
                    && !paths.Contains(file.OldPath, StringComparer.Ordinal))
                {
                    paths.Add(file.OldPath);
                }

                if (!paths.Contains(file.Path, StringComparer.Ordinal))
                {
                    paths.Add(file.Path);
                }
            }

            var whitespace = _whitespace();
            var limit = LargeDiff.Limit;
            Task<IReadOnlyList<DiffFile>> ReadAsync(IReadOnlyList<string> filter, DiffWhitespace mode) =>
                comparisonFrom is not null && comparisonTo is not null
                    ? _session.ReadComparisonDiffAsync(comparisonFrom, comparisonTo, filter, mode, limit, token)
                    : _session.ReadCommitDiffAsync(sha!, filter, mode, limit, token);
            var diffFiles = await ReadAsync(paths, whitespace);
            IReadOnlyList<DiffFile> exactFiles = [];
            if (diffFiles.Any(diffFile => diffFile.IsTooLarge))
            {
                (diffFiles, exactFiles) = await ReadFileByFileAsync(files, whitespace, ReadAsync);
            }
            else if (whitespace != DiffWhitespace.Exact
                && files.Take(MultiFileMaxFiles).Any(file => WhitespaceDiff.CanHide(FindDiffFile(diffFiles, file))))
            {
                exactFiles = await ReadAsync(paths, DiffWhitespace.Exact);
                if (exactFiles.Any(diffFile => diffFile.IsTooLarge))
                {
                    (diffFiles, exactFiles) = await ReadFileByFileAsync(files, whitespace, ReadAsync);
                }
            }

            token.ThrowIfCancellationRequested();
            var lines = new List<DiffLine>();
            var sources = new List<SyntaxFileSource?>();
            var images = new List<ImageComparison>();
            var totalLines = 0;
            var notShown = 0;
            for (var i = 0; i < files.Count; i++)
            {
                if (i >= MultiFileMaxFiles || totalLines >= MultiFileMaxLines)
                {
                    notShown = files.Count - i;
                    break;
                }

                var file = files[i];
                var diffFile = FindDiffFile(diffFiles, file);
                var exactFile = FindDiffFile(exactFiles, file);
                var hidden = WhitespaceDiff.Hides(diffFile, exactFile);
                diffFile ??= exactFile;
                var image = diffFile is not null && images.Count < ImagePreviewReader.MaxSmallImages
                    ? await ReadImageAsync(diffFile, sha, comparisonTo, ImagePreviewReader.MaxSmallBytes, token)
                    : null;
                token.ThrowIfCancellationRequested();
                if (image is { IsTooLarge: false })
                {
                    images.Add(image with { Title = file.DisplayPath });
                    continue;
                }

                lines.Add(new DiffLine(DiffLineKind.FileHeader, null, null, file.DisplayPath));
                totalLines++;
                sources.Add(SyntaxFileSource.FromBlobs(diffFile));
                var fileLines = new List<DiffLine>();
                if (diffFile is null)
                {
                    fileLines.Add(new DiffLine(DiffLineKind.Message, null, null, "No diff"));
                }
                else if (image is not null)
                {
                    fileLines.Add(new DiffLine(DiffLineKind.Message, null, null, ImagePreviewReader.NotSmallMessage));
                }
                else if (diffFile.IsBinary)
                {
                    fileLines.Add(new DiffLine(DiffLineKind.Message, null, null, "Binary file"));
                }
                else if (diffFile.IsTooLarge && !hidden)
                {
                    if (diffFile.IsRenamed)
                    {
                        fileLines.Add(WhitespaceDiff.RenamedLine(diffFile.OldPath, hidden: true));
                    }

                    fileLines.Add(new DiffLine(DiffLineKind.Message, null, null, LargeDiffState.Message));
                }
                else if (diffFile.IsRenamed && (hidden || diffFile.Hunks.Count == 0))
                {
                    var oldPath = diffFile.OldPath.Length > 0 ? diffFile.OldPath : file.OldPath ?? string.Empty;
                    fileLines.Add(WhitespaceDiff.RenamedLine(oldPath, hidden));
                    if (hidden)
                    {
                        fileLines.Add(WhitespaceDiff.HiddenLine(diffFile));
                    }
                }
                else if (hidden)
                {
                    fileLines.Add(WhitespaceDiff.HiddenLine(diffFile));
                }
                else
                {
                    foreach (var hunk in diffFile.Hunks)
                    {
                        fileLines.AddRange(hunk.Lines);
                    }
                }

                var available = MultiFileMaxLines - totalLines;
                if (fileLines.Count > available)
                {
                    lines.AddRange(fileLines.Take(available));
                    totalLines = MultiFileMaxLines;
                    notShown = files.Count - i - 1;
                    break;
                }

                lines.AddRange(fileLines);
                totalLines += fileLines.Count;
            }

            if (notShown > 0)
            {
                lines.Add(new DiffLine(DiffLineKind.Message, null, null, $"\u2026 {notShown} more files not shown"));
            }

            var deadline = ColorDeadline(_staleDetails, token);
            var colored = await WithColorsAsync(_isOnScreen(), deadline, lines, sources, token);
            var anyHidden = lines.Any(WhitespaceDiff.IsHiddenLine);
            var anyLarge = lines.Any(LargeDiffState.IsLargeLine);
            ShowDiff(
                header,
                colored,
                anyHidden ? WhitespaceDiff.SomeHiddenNotice : null,
                anyLarge ? LargeDiffState.SomeMessage : null,
                images.Count > 0 ? images : null);
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            ShowDiff(UiErrors.Failed(_fileLog, "Could not load the diff. Try again.", exception), []);
        }
    }

    private Task<ImageComparison?> ReadImageAsync(
        DiffFile file,
        string? sha,
        string? comparisonTo,
        int maxBytes,
        CancellationToken token) =>
        ImagePreviewReader.ReadAsync(
            _session.Runner, _session.RepoPath, file, comparisonTo ?? sha ?? string.Empty, workingPath: null, maxBytes, token);

    // One read of all paths stops at a file that is too large, so each file is read alone. A read of the whole
    // selection could then lose the files after it.
    private static async Task<(IReadOnlyList<DiffFile> Visible, IReadOnlyList<DiffFile> Exact)> ReadFileByFileAsync(
        IReadOnlyList<CommitFileItem> files,
        DiffWhitespace whitespace,
        Func<IReadOnlyList<string>, DiffWhitespace, Task<IReadOnlyList<DiffFile>>> read)
    {
        var visible = new List<DiffFile>();
        var exact = new List<DiffFile>();
        var lines = 0;
        foreach (var file in files.Take(MultiFileMaxFiles))
        {
            string[] paths = file.OldPath is { Length: > 0 } oldPath && oldPath != file.Path ? [oldPath, file.Path] : [file.Path];
            var found = await read(paths, whitespace);
            visible.AddRange(found);
            if (whitespace != DiffWhitespace.Exact && WhitespaceDiff.CanHide(FindDiffFile(found, file)))
            {
                exact.AddRange(await read(paths, DiffWhitespace.Exact));
            }

            lines += found.Sum(diffFile => diffFile.Hunks.Sum(hunk => hunk.Lines.Count));
            if (lines >= MultiFileMaxLines)
            {
                break;
            }
        }

        return (visible, exact);
    }

    private static DiffFile? FindDiffFile(IReadOnlyList<DiffFile> diffFiles, CommitFileItem file) =>
        diffFiles.FirstOrDefault(candidate =>
            string.Equals(candidate.NewPath, file.Path, StringComparison.Ordinal)
            || string.Equals(candidate.OldPath, file.Path, StringComparison.Ordinal)
            || (!string.IsNullOrEmpty(file.OldPath)
                && (string.Equals(candidate.NewPath, file.OldPath, StringComparison.Ordinal)
                    || string.Equals(candidate.OldPath, file.OldPath, StringComparison.Ordinal))));

    private async Task LoadSingleCommitFileDiffAsync(
        CommitFileItem file,
        string? sha,
        string? comparisonFrom,
        string? comparisonTo)
    {
        KeepDiffUntilReplaced(file.DisplayPath);
        var cancellation = new CancellationTokenSource();
        _fileDiffCancellation = cancellation;
        var token = cancellation.Token;

        try
        {
            var limit = LargeDiff.Limit;
            var (files, hidden) = await WhitespaceDiff.ReadAsync(_whitespace(), whitespace =>
                comparisonFrom is not null && comparisonTo is not null
                    ? _session.ReadComparisonDiffAsync(comparisonFrom, comparisonTo, file.Path, file.OldPath, whitespace, limit, token)
                    : _session.ReadCommitDiffAsync(sha!, file.Path, file.OldPath, whitespace, limit, token));
            token.ThrowIfCancellationRequested();

            var diffFile = files.FirstOrDefault();
            if (diffFile is null)
            {
                ShowDiff($"{file.DisplayPath} (no diff)", []);
                return;
            }

            if (!hidden && files.Any(candidate => candidate.IsTooLarge))
            {
                ShowDiff(
                    file.DisplayPath,
                    diffFile.IsRenamed ? [WhitespaceDiff.RenamedLine(diffFile.OldPath, hidden: true)] : [],
                    largeNotice: LargeDiffState.Message);
                return;
            }

            if (await ReadImageAsync(diffFile, sha, comparisonTo, ImagePreviewReader.MaxBytes, token) is { } picture)
            {
                token.ThrowIfCancellationRequested();
                ShowDiff(
                    file.DisplayPath,
                    diffFile.IsBinary ? [] : [WhitespaceDiff.RenamedLine(diffFile.OldPath, hidden: false)],
                    images: [picture]);
                return;
            }

            if (diffFile.IsBinary)
            {
                var message = await FormatCommitBinaryMessageAsync(
                    sha ?? string.Empty,
                    comparisonFrom,
                    comparisonTo,
                    file,
                    diffFile,
                    token);
                token.ThrowIfCancellationRequested();
                ShowDiff(file.DisplayPath, [new DiffLine(DiffLineKind.Message, null, null, message)]);
                return;
            }

            if (diffFile.IsRenamed && (hidden || diffFile.Hunks.Count == 0))
            {
                var oldPath = diffFile.OldPath.Length > 0 ? diffFile.OldPath : file.OldPath ?? string.Empty;
                ShowDiff(
                    file.DisplayPath,
                    [WhitespaceDiff.RenamedLine(oldPath, hidden)],
                    hidden ? WhitespaceDiff.NoticeFor(diffFile) : null);
                return;
            }

            if (hidden)
            {
                ShowDiff(file.DisplayPath, [], WhitespaceDiff.NoticeFor(diffFile));
                return;
            }

            var lines = new List<DiffLine>();
            foreach (var hunk in diffFile.Hunks)
            {
                lines.AddRange(hunk.Lines);
            }

            var deadline = ColorDeadline(_staleDetails, token);
            ShowDiff(
                file.DisplayPath,
                await WithColorsAsync(
                    _isOnScreen(), deadline, lines, [SyntaxFileSource.FromBlobs(diffFile)], token));
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            ShowDiff(UiErrors.Failed(_fileLog, "Could not load the diff. Try again.", exception), []);
        }
    }

    private static string FormatBinarySize(long? size) =>
        size is { } bytes ? $"Binary file, {bytes} bytes" : "Binary file";

    private async Task<long?> TryReadBlobSizeAsync(string objectName, CancellationToken cancellationToken)
    {
        var result = await _session.Runner.RunAsync(
            _session.RepoPath,
            ["cat-file", "-s", objectName],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken);
        if (result.ExitCode != 0)
        {
            return null;
        }

        return long.TryParse(
            result.StandardOutput.Trim(),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var size)
            ? size
            : null;
    }
}
