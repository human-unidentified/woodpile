using System.Diagnostics.CodeAnalysis;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Blame;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public sealed partial class RepoBrowserViewModel
{
    private const int ContentsMaxBytes = 2 * 1024 * 1024;
    private const string BinaryContentsMessage = "Binary file";
    private const string EmptyContentsMessage = "The file is empty.";
    private const string TooLargeContentsMessage = "File is larger than 2 MB";
    private const string LfsPointerNotice = "Git LFS pointer. The content is not downloaded.";
    private const string NoContentsMatchesStatus = "No matches";
    private static readonly TimeSpan LoadingHintDelay = TimeSpan.FromMilliseconds(150);

    private readonly DiffDisplayViewModel _fallbackDiff = new();
    private readonly Func<string, long, int, CancellationToken, Task<BlobContent>> _readBlob = null!;
    [SuppressMessage("Usage", "CA2213", Justification = "The load that gets the source disposes it when it ends. Dispose only cancels it.")]
    private CancellationTokenSource? _contentsCancellation;
    [SuppressMessage("Usage", "CA2213", Justification = "The load that gets the source disposes it when it ends. Dispose only cancels it.")]
    private CancellationTokenSource? _syntaxCancellation;
    private IUiTimer? _loadingHintTimer;
    private int _syntaxGeneration;
    private int _syntaxRevision;
    private string _contentsFilePath = string.Empty;
    private string _contentsFileOid = string.Empty;
    private int _contentsFileLines;
    private FileSyntax? _contentsSyntax;
    private bool _showContentsLoading;
    private int _contentsGeneration;
    private IReadOnlyList<string>? _contentsLines;
    private IReadOnlyList<ImageComparison>? _contentsImages;
    private IReadOnlyList<RepoTreeRow> _contentsEntries = [];
    private bool _isContentsFolder;
    private bool _isContentsLoading;
    private string _contentsMessage = string.Empty;
    private string _contentsNotice = string.Empty;
    private bool _isContentsFindVisible;
    private string _contentsFindText = string.Empty;
    private string _contentsFindStatus = string.Empty;
    private int _currentContentsLine;
    private long _contentsScrollVersion;
    private int _contentsFindMatchLine = -1;
    private int _contentsFindMatchColumn = -1;
    private string _contentsFindMatchText = string.Empty;
    private IReadOnlyList<string>? _contentsFindMatchLines;
    private BlameViewModel? _blame;
    private int? _blameLine;
    private bool _blameActive;

    /// <summary>The diff font and display preferences, shared with the main window.</summary>
    public DiffDisplayViewModel Diff => _dependencies?.Diff ?? _fallbackDiff;

    public IReadOnlyList<string>? ContentsLines => _contentsLines;

    public bool HasContentsLines => _contentsLines is { Count: > 0 };

    public IReadOnlyList<ImageComparison>? ContentsImages => _contentsImages;

    /// <summary>The syntax colors of the file in Contents, when they are ready. Null keeps plain text.</summary>
    public FileSyntax? ContentsSyntax => _contentsSyntax;

    public IReadOnlyList<RepoTreeRow> ContentsEntries => _contentsEntries;

    public bool HasContentsEntries => _contentsEntries.Count > 0;

    public bool IsContentsFolder => _isContentsFolder;

    public bool IsContentsLoading => _isContentsLoading;

    public bool ShowContentsLoading => _showContentsLoading;

    public string ContentsLoadingText => _isContentsFolder ? "Loading folder..." : "Loading file...";

    public string ContentsMessage => _contentsMessage;

    public bool HasContentsMessage => _contentsMessage.Length > 0;

    public string ContentsNotice => _contentsNotice;

    public bool HasContentsNotice => _contentsNotice.Length > 0;

    public int CurrentContentsLine
    {
        get => _currentContentsLine;
        set
        {
            if (_disposed)
            {
                return;
            }

            if (SetField(ref _currentContentsLine, value))
            {
                OnPropertyChanged(nameof(CurrentContentsLineText));
            }
        }
    }

    public string? CurrentContentsLineText
    {
        get
        {
            var lines = _contentsLines;
            var line = _currentContentsLine;
            return lines is not null && line > 0 && line <= lines.Count ? lines[line - 1] : null;
        }
    }

    public bool IsContentsFindVisible
    {
        get => _isContentsFindVisible;
        set
        {
            if (!_disposed)
            {
                SetField(ref _isContentsFindVisible, value);
            }
        }
    }

    public string ContentsFindText
    {
        get => _contentsFindText;
        set
        {
            if (!_disposed && SetField(ref _contentsFindText, value ?? string.Empty))
            {
                ResetContentsFindMatch();
                ContentsFindStatus = string.Empty;
                NotifyContentsFindNavigationChanged();
            }
        }
    }

    public string ContentsFindStatus
    {
        get => _contentsFindStatus;
        private set
        {
            if (!_disposed)
            {
                SetField(ref _contentsFindStatus, value);
            }
        }
    }

    public bool CanFindPreviousInContents => CanNavigateContentsMatches;

    public bool CanFindNextInContents => CanNavigateContentsMatches;

    private bool CanNavigateContentsMatches =>
        _contentsLines is { Count: > 0 } && _contentsFindText.Length > 0 &&
        _contentsFindStatus != NoContentsMatchesStatus;

    /// <summary>The Blame model while the Blame tab of this window is open on a file.</summary>
    public BlameViewModel? Blame => _blameActive ? _blame : null;

    /// <summary>Asks the view to select a line and bring its character range into view.</summary>
    public event EventHandler<RepoContentsScrollTarget>? ContentsScrollRequested;

    internal int ContentsGeneration => _contentsGeneration;

    internal long ContentsScrollVersion => _contentsScrollVersion;

    internal bool IsCurrentContentsScroll(int generation, long version, RepoContentsScrollTarget target) =>
        !_disposed && _detailMode == BrowserDetailMode.Contents && generation == _contentsGeneration && version == _contentsScrollVersion &&
        _contentsLines is { Count: > 0 } lines && target.Line >= 1 && target.Line <= lines.Count &&
        _currentContentsLine == target.Line;

    /// <summary>Shows the search box of Contents. The view moves the focus to the box.</summary>
    public void OpenContentsFind()
    {
        if (_disposed || _detailMode != BrowserDetailMode.Contents || !HasContentsLines)
        {
            return;
        }

        IsContentsFindVisible = true;
        ContentsFindStatus = string.Empty;
        NotifyContentsFindNavigationChanged();
    }

    public void CloseContentsFind()
    {
        if (!_disposed)
        {
            IsContentsFindVisible = false;
            NotifyContentsFindNavigationChanged();
        }
    }

    /// <summary>
    /// Selects the next (or previous) occurrence of <see cref="ContentsFindText"/>, ignoring case. The search
    /// wraps around. Overlapping occurrences count, each at its own starting column.
    /// </summary>
    public void FindInContents(bool forward)
    {
        var lines = _contentsLines;
        if (_disposed || _detailMode != BrowserDetailMode.Contents || lines is null || lines.Count == 0 || _contentsFindText.Length == 0)
        {
            ContentsFindStatus = string.Empty;
            NotifyContentsFindNavigationChanged();
            return;
        }

        var needle = _contentsFindText;
        var currentLine = _currentContentsLine - 1;
        var tracked = _contentsFindMatchLines == lines &&
            string.Equals(_contentsFindMatchText, needle, StringComparison.Ordinal) &&
            _contentsFindMatchLine >= 0 && currentLine == _contentsFindMatchLine;
        var trackedLine = tracked ? _contentsFindMatchLine : -1;
        var trackedColumn = tracked ? _contentsFindMatchColumn : -1;
        (int Line, int Column)? first = null;
        (int Line, int Column)? last = null;
        (int Line, int Column)? next = null;
        (int Line, int Column)? previous = null;
        var firstOrdinal = 0;
        var lastOrdinal = 0;
        var nextOrdinal = 0;
        var previousOrdinal = 0;
        var total = 0;
        for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var text = lines[lineIndex];
            var start = 0;
            while (start <= text.Length - needle.Length)
            {
                var column = text.IndexOf(needle, start, StringComparison.OrdinalIgnoreCase);
                if (column < 0)
                {
                    break;
                }

                var ordinal = ++total;
                var match = (Line: lineIndex, Column: column);
                if (first is null)
                {
                    first = match;
                    firstOrdinal = ordinal;
                }

                last = match;
                lastOrdinal = ordinal;
                if (tracked)
                {
                    if (lineIndex < trackedLine || (lineIndex == trackedLine && column < trackedColumn))
                    {
                        previous = match;
                        previousOrdinal = ordinal;
                    }
                    else if (next is null &&
                             (lineIndex > trackedLine || (lineIndex == trackedLine && column > trackedColumn)))
                    {
                        next = match;
                        nextOrdinal = ordinal;
                    }
                }
                else
                {
                    if (next is null && lineIndex > currentLine)
                    {
                        next = match;
                        nextOrdinal = ordinal;
                    }

                    if (lineIndex < currentLine)
                    {
                        previous = match;
                        previousOrdinal = ordinal;
                    }
                }

                start = column + 1;
            }
        }

        if (total == 0)
        {
            ResetContentsFindMatch();
            ContentsFindStatus = NoContentsMatchesStatus;
            NotifyContentsFindNavigationChanged();
            return;
        }

        var target = forward ? next ?? first!.Value : previous ?? last!.Value;
        var targetOrdinal = forward
            ? next is null ? firstOrdinal : nextOrdinal
            : previous is null ? lastOrdinal : previousOrdinal;
        _contentsFindMatchLines = lines;
        _contentsFindMatchText = needle;
        _contentsFindMatchLine = target.Line;
        _contentsFindMatchColumn = target.Column;
        ContentsFindStatus = $"{targetOrdinal} of {total}";
        NotifyContentsFindNavigationChanged();
        SelectContentsLine(target.Line + 1, target.Column, needle.Length);
    }

    public Task OpenContentsEntryAsync(RepoTreeRow entry)
    {
        if (_disposed || !_isAvailable || entry is null)
        {
            return Task.CompletedTask;
        }

        return SelectPathAsync(entry.Path, entry.Kind);
    }

    private void SelectContentsLine(int line, int column, int length)
    {
        var count = _contentsLines?.Count ?? 0;
        if (count == 0)
        {
            return;
        }

        var clamped = Math.Clamp(line, 1, count);
        CurrentContentsLine = clamped;
        ++_contentsScrollVersion;
        ContentsScrollRequested?.Invoke(this, new RepoContentsScrollTarget(clamped, column, length));
    }

    private void ResetContentsFindMatch()
    {
        _contentsFindMatchLines = null;
        _contentsFindMatchText = string.Empty;
        _contentsFindMatchLine = -1;
        _contentsFindMatchColumn = -1;
    }

    private void OnViewStateChanged(RepoBrowserHistoryChange reason, HistoryRestoreRequest? restore)
    {
        if (_disposed)
        {
            return;
        }

        ++_contentsGeneration;
        CancelLastChange();
        CancelContentsLoad();
        ResetBlame();
        ClearContents();
        UpdateHistory(reason, restore);
        NotifyHistoryDisplayChanged();
        if (_detailMode == BrowserDetailMode.Contents)
        {
            StartContentsLoad(_contentsGeneration);
        }
        else if (_detailMode == BrowserDetailMode.Blame && CanBlame)
        {
            StartBlame();
        }
    }

    private void StartContentsLoad(int generation)
    {
        if (_detailMode != BrowserDetailMode.Contents)
        {
            return;
        }

        if (!_isAvailable)
        {
            SetContentsMessage("The repository is not available.");
            return;
        }

        if (!HasSelection)
        {
            return;
        }

        if (_isRootSelected)
        {
            _isContentsFolder = true;
            if (_commitSha.Length == 0)
            {
                SetContentsMessage(_treeHint.Length > 0 ? _treeHint : "This repository has no commits.");
                return;
            }

            BeginFolderLoad(string.Empty, RootTreeish(_commitSha), generation);
            return;
        }

        if (_selectedRow is not { } row)
        {
            return;
        }

        if (row.Kind == TreeEntryKind.Tree)
        {
            _isContentsFolder = true;
            BeginFolderLoad(row.Path, row.Oid, generation);
        }
        else if (row.Kind == TreeEntryKind.Submodule)
        {
            _isContentsFolder = false;
            SetContentsMessage($"Submodule at {row.ShortOid}. Its files are not shown here.");
        }
        else if (row.Kind is TreeEntryKind.Blob or TreeEntryKind.Symlink)
        {
            _isContentsFolder = false;
            if (row.Size is not { } size)
            {
                SetContentsMessage("The file size is not available.");
                return;
            }

            BeginFileLoad(row.Path, row.Oid, size, generation);
        }
    }

    private void BeginFolderLoad(string parentPath, string treeish, int generation)
    {
        _isContentsLoading = true;
        BeginLoadingHint();
        NotifyContentsChanged();
        var source = NewContentsSource();
        var token = source.Token;
        _observeChild(LoadFolderContentsAsync(parentPath, treeish, generation, source, token));
    }

    private async Task LoadFolderContentsAsync(
        string parentPath,
        string treeish,
        int generation,
        CancellationTokenSource source,
        CancellationToken token)
    {
        try
        {
            var entries = await LoadEntriesAsync(treeish, treeish, token);
            token.ThrowIfCancellationRequested();
            if (!IsCurrentContents(generation, token))
            {
                return;
            }

            var rows = new List<RepoTreeRow>(entries.Count);
            foreach (var entry in entries)
            {
                var path = parentPath.Length == 0 ? entry.Name : $"{parentPath}/{entry.Name}";
                rows.Add(new RepoTreeRow(entry, path, 0));
            }

            _isContentsFolder = true;
            _contentsEntries = rows;
            _contentsLines = null;
            _contentsImages = null;
            _contentsNotice = string.Empty;
            _contentsMessage = rows.Count == 0 ? "This folder is empty." : string.Empty;
            ResetContentsFindMatch();
            _isContentsFindVisible = false;
            _contentsFindText = string.Empty;
            _contentsFindStatus = string.Empty;
            _currentContentsLine = 0;
            _isContentsLoading = false;
            StopLoadingHint();
            NotifyContentsChanged();
            StartLastChange(parentPath, rows, generation);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (IsContentsError(exception))
        {
            if (IsCurrentContents(generation, token))
            {
                SetContentsMessage(_describeError("Could not read this folder. Try again.", exception));
            }
        }
        finally
        {
            FinishContentsSource(source);
        }
    }

    private void BeginFileLoad(string path, string oid, long size, int generation)
    {
        _isContentsLoading = true;
        BeginLoadingHint();
        NotifyContentsChanged();
        var source = NewContentsSource();
        var token = source.Token;
        _observeChild(LoadFileContentsAsync(path, oid, size, generation, source, token));
    }

    private async Task LoadFileContentsAsync(
        string path,
        string oid,
        long size,
        int generation,
        CancellationTokenSource source,
        CancellationToken token)
    {
        try
        {
            var picture = await ReadContentsImageAsync(path, oid, size, token);
            var content = picture is null ? await _readBlob(oid, size, ContentsMaxBytes, token).WaitAsync(token) : null;
            token.ThrowIfCancellationRequested();
            if (!IsCurrentContents(generation, token))
            {
                return;
            }

            _isContentsFolder = false;
            _contentsEntries = [];
            _isContentsFindVisible = false;
            _contentsFindText = string.Empty;
            _contentsFindStatus = string.Empty;
            _currentContentsLine = 0;
            _contentsMessage = string.Empty;
            _contentsNotice = string.Empty;
            _contentsLines = null;
            _contentsImages = picture is null ? null : [picture];
            var lineCount = 0;
            switch (content?.Kind)
            {
                case BlobContentKind.Text:
                    var lines = SplitLines(content!.Text);
                    if (lines.Length == 0)
                    {
                        _contentsMessage = EmptyContentsMessage;
                    }
                    else
                    {
                        _contentsLines = lines;
                        lineCount = lines.Length;
                    }

                    break;
                case BlobContentKind.Empty:
                    _contentsMessage = EmptyContentsMessage;
                    break;
                case BlobContentKind.Binary:
                    _contentsMessage = BinaryContentsMessage;
                    break;
                case BlobContentKind.TooLarge:
                    _contentsMessage = TooLargeContentsMessage;
                    break;
                case BlobContentKind.LfsPointer:
                    _contentsNotice = LfsPointerNotice;
                    _contentsLines = SplitLines(content!.Text);
                    lineCount = _contentsLines.Count;
                    break;
            }

            _contentsFilePath = lineCount > 0 ? path : string.Empty;
            _contentsFileOid = lineCount > 0 ? oid : string.Empty;
            _contentsFileLines = lineCount;
            _isContentsLoading = false;
            StopLoadingHint();
            NotifyContentsChanged();
            if (lineCount > 0)
            {
                StartFileSyntaxLoad(path, oid, lineCount, generation);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (IsContentsError(exception))
        {
            if (IsCurrentContents(generation, token))
            {
                SetContentsMessage(_describeError("Could not read the file. Try again.", exception));
            }
        }
        finally
        {
            FinishContentsSource(source);
        }
    }

    // A text file with an image name, for example a Git LFS pointer, shows as text.
    private async Task<ImageComparison?> ReadContentsImageAsync(string path, string oid, long size, CancellationToken token)
    {
        if (_session is null || !ImagePreviewReader.IsImagePath(path))
        {
            return null;
        }

        var side = size > ImagePreviewReader.MaxBytes
            ? new ImageSide(null, size)
            : await ImagePreviewReader.ReadBlobAsync(
                _session.Runner, _session.RepoPath, oid, ImagePreviewReader.MaxBytes, token);
        return side.Content is { } content && !content.AsSpan().Contains((byte)0)
            ? null
            : new ImageComparison(Before: null, side, IsSingleVersion: true);
    }

    /// <summary>Shows Blame of the file with the current line of Contents selected.</summary>
    public void BlameContentsLine()
    {
        if (!_disposed && CanBlame && _currentContentsLine > 0)
        {
            _blameLine = _currentContentsLine;
            DetailMode = BrowserDetailMode.Blame;
            _blameLine = null;
        }
    }

    private void StartBlame()
    {
        if (_dependencies is null || SelectedPath is not { Length: > 0 } path || _commitSha.Length == 0)
        {
            return;
        }

        EnsureBlame();
        if (_blame is not { } blame)
        {
            return;
        }

        blame.Reset();
        _blameActive = true;
        OnPropertyChanged(nameof(Blame));
        _observeChild(blame.OpenAsync(new BlameTarget(path, _commitSha, _blameLine)));
    }

    private void EnsureBlame()
    {
        if (_blame is not null || _dependencies is null)
        {
            return;
        }

        var blame = new BlameViewModel(_session, _dependencies.Ui, _dependencies.Syntax, _ => { })
        {
            ShowCommitEnabled = true,
        };
        blame.CloseRequested += OnBlameCloseRequested;
        blame.OptimizeRequested += OnBlameOptimizeRequested;
        blame.ShowCommitRequested += OnBlameShowCommitRequested;
        _blame = blame;
    }

    private void OnBlameCloseRequested(object? sender, EventArgs e)
    {
        if (!_disposed)
        {
            DetailMode = BrowserDetailMode.Contents;
        }
    }

    private void OnBlameOptimizeRequested(object? sender, EventArgs e)
    {
        if (!_disposed && _dependencies?.OptimizeAsync is { } optimize)
        {
            _observeChild(optimize());
        }
    }

    private void ResetBlame()
    {
        if (_blameActive)
        {
            _blameActive = false;
            OnPropertyChanged(nameof(Blame));
        }

        _blame?.Reset();
    }

    private void DisposeBlame()
    {
        var blame = _blame;
        _blame = null;
        _blameActive = false;
        if (blame is null)
        {
            return;
        }

        blame.CloseRequested -= OnBlameCloseRequested;
        blame.OptimizeRequested -= OnBlameOptimizeRequested;
        blame.ShowCommitRequested -= OnBlameShowCommitRequested;
        blame.Reset();
        blame.Dispose();
    }

    private CancellationTokenSource NewContentsSource()
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _contentsCancellation = source;
        return source;
    }

    private void BeginLoadingHint()
    {
        _loadingHintTimer?.Stop();
        SetShowContentsLoading(false);
        if (_dependencies is null)
        {
            SetShowContentsLoading(true);
            return;
        }

        _loadingHintTimer ??= _dependencies.Ui.CreateTimer(LoadingHintDelay, OnLoadingHintElapsed);
        _loadingHintTimer.Start();
    }

    private void OnLoadingHintElapsed()
    {
        _loadingHintTimer?.Stop();
        if (_isContentsLoading)
        {
            SetShowContentsLoading(true);
        }
    }

    private void StopLoadingHint()
    {
        _loadingHintTimer?.Stop();
        SetShowContentsLoading(false);
    }

    private void SetShowContentsLoading(bool value)
    {
        if (_showContentsLoading != value)
        {
            _showContentsLoading = value;
            OnPropertyChanged(nameof(ShowContentsLoading));
        }
    }

    private void CancelContentsLoad()
    {
        var source = _contentsCancellation;
        _contentsCancellation = null;
        if (source is null)
        {
            return;
        }

        try
        {
            source.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void FinishContentsSource(CancellationTokenSource source)
    {
        if (ReferenceEquals(_contentsCancellation, source))
        {
            _contentsCancellation = null;
        }

        source.Dispose();
    }

    private bool IsCurrentContents(int generation, CancellationToken token) =>
        !_disposed && !token.IsCancellationRequested && generation == _contentsGeneration &&
        _detailMode == BrowserDetailMode.Contents && _isAvailable;

    private static bool IsContentsError(Exception exception) =>
        IsExpected(exception) || exception is UnauthorizedAccessException;

    private static string[] SplitLines(string text)
    {
        if (text.Length == 0)
        {
            return [];
        }

        var lines = text.Split('\n');
        var count = text[^1] == '\n' ? lines.Length - 1 : lines.Length;
        if (count <= 0)
        {
            return [];
        }

        var result = new string[count];
        for (var i = 0; i < count; i++)
        {
            result[i] = i < lines.Length - 1 && lines[i].EndsWith('\r')
                ? lines[i][..^1]
                : lines[i];
        }

        return result;
    }

    private void ClearContents()
    {
        ClearFileSyntax();
        ResetContentsFindMatch();
        _contentsLines = null;
        _contentsImages = null;
        _contentsEntries = [];
        _isContentsFolder = false;
        _contentsMessage = string.Empty;
        _contentsNotice = string.Empty;
        _isContentsFindVisible = false;
        _contentsFindText = string.Empty;
        _contentsFindStatus = string.Empty;
        _currentContentsLine = 0;
        _isContentsLoading = false;
        StopLoadingHint();
        NotifyContentsChanged();
    }

    private void SetContentsMessage(string message)
    {
        ClearFileSyntax();
        ResetContentsFindMatch();
        _contentsLines = null;
        _contentsImages = null;
        _contentsEntries = [];
        _contentsMessage = message;
        _contentsNotice = string.Empty;
        _isContentsFindVisible = false;
        _contentsFindText = string.Empty;
        _contentsFindStatus = string.Empty;
        _currentContentsLine = 0;
        _isContentsLoading = false;
        StopLoadingHint();
        NotifyContentsChanged();
    }

    private void NotifyContentsChanged()
    {
        OnPropertyChanged(nameof(ContentsLines));
        OnPropertyChanged(nameof(ContentsImages));
        OnPropertyChanged(nameof(HasContentsLines));
        OnPropertyChanged(nameof(ContentsEntries));
        OnPropertyChanged(nameof(HasContentsEntries));
        OnPropertyChanged(nameof(ShowLastChangeColumn));
        OnPropertyChanged(nameof(IsContentsFolder));
        OnPropertyChanged(nameof(IsContentsLoading));
        OnPropertyChanged(nameof(ShowContentsLoading));
        OnPropertyChanged(nameof(ContentsLoadingText));
        OnPropertyChanged(nameof(ContentsMessage));
        OnPropertyChanged(nameof(HasContentsMessage));
        OnPropertyChanged(nameof(ContentsNotice));
        OnPropertyChanged(nameof(HasContentsNotice));
        OnPropertyChanged(nameof(IsContentsFindVisible));
        OnPropertyChanged(nameof(ContentsFindText));
        OnPropertyChanged(nameof(ContentsFindStatus));
        NotifyContentsFindNavigationChanged();
        OnPropertyChanged(nameof(CurrentContentsLine));
        OnPropertyChanged(nameof(CurrentContentsLineText));
        OnPropertyChanged(nameof(ContentsSyntax));
    }

    private void StartFileSyntaxLoad(string path, string oid, int lines, int contentGeneration)
    {
        var service = _dependencies?.Syntax;
        if (service is null)
        {
            return;
        }

        CancelSyntaxLoad();
        var syntaxGeneration = ++_syntaxGeneration;
        _contentsSyntax = null;
        _syntaxRevision = service.Revision;
        if (!service.IsEnabled || lines <= 0 || path.Length == 0 || oid.Length == 0)
        {
            return;
        }

        var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _syntaxCancellation = source;
        var token = source.Token;
        _observeChild(LoadFileSyntaxAsync(
            service, path, oid, lines, contentGeneration, syntaxGeneration, source, token));
    }

    private async Task LoadFileSyntaxAsync(
        SyntaxService service,
        string path,
        string oid,
        int lines,
        int contentGeneration,
        int syntaxGeneration,
        CancellationTokenSource source,
        CancellationToken token)
    {
        try
        {
            var colors = await service.LoadBlobAsync(
                new SyntaxRepository(_session.RepoPath, _session.Runner), path, oid, lines, token).WaitAsync(token);
            token.ThrowIfCancellationRequested();
            if (!IsCurrentSyntax(contentGeneration, syntaxGeneration, token))
            {
                return;
            }

            _syntaxRevision = service.Revision;
            _contentsSyntax = colors is null
                ? null
                : new FileSyntax(colors, service.Theme(isDark: false), service.Theme(isDark: true));
            NotifySyntaxChanged();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (IsContentsError(exception))
        {
            if (IsCurrentSyntax(contentGeneration, syntaxGeneration, token))
            {
                _contentsSyntax = null;
                NotifySyntaxChanged();
            }
        }
        finally
        {
            FinishSyntaxSource(source);
        }
    }

    private bool IsCurrentSyntax(int contentGeneration, int syntaxGeneration, CancellationToken token) =>
        !_disposed && !token.IsCancellationRequested && syntaxGeneration == _syntaxGeneration &&
        contentGeneration == _contentsGeneration && _detailMode == BrowserDetailMode.Contents && _isAvailable &&
        _contentsLines is { Count: > 0 };

    private void OnSyntaxSettingsChanged()
    {
        if (_disposed || _dependencies is null || _detailMode != BrowserDetailMode.Contents || _isContentsFolder ||
            _contentsLines is not { Count: > 0 } || _contentsFileLines <= 0 ||
            _contentsFilePath.Length == 0 || _contentsFileOid.Length == 0)
        {
            return;
        }

        var service = _dependencies.Syntax;
        if (!service.IsEnabled)
        {
            ClearFileSyntax(clearFile: false);
            NotifySyntaxChanged();
            return;
        }

        if (service.Revision != _syntaxRevision)
        {
            ClearFileSyntax(clearFile: false);
            NotifySyntaxChanged();
            StartFileSyntaxLoad(_contentsFilePath, _contentsFileOid, _contentsFileLines, _contentsGeneration);
            return;
        }

        if (_contentsSyntax is { } syntax)
        {
            _contentsSyntax = new FileSyntax(syntax.Colors, service.Theme(isDark: false), service.Theme(isDark: true));
            NotifySyntaxChanged();
        }
    }

    private void ClearFileSyntax(bool clearFile = true)
    {
        CancelSyntaxLoad();
        ++_syntaxGeneration;
        _contentsSyntax = null;
        _syntaxRevision = _dependencies?.Syntax.Revision ?? 0;
        if (clearFile)
        {
            _contentsFilePath = string.Empty;
            _contentsFileOid = string.Empty;
            _contentsFileLines = 0;
        }
    }

    private void CancelSyntaxLoad()
    {
        var source = _syntaxCancellation;
        _syntaxCancellation = null;
        if (source is null)
        {
            return;
        }

        try
        {
            source.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void FinishSyntaxSource(CancellationTokenSource source)
    {
        if (ReferenceEquals(_syntaxCancellation, source))
        {
            _syntaxCancellation = null;
        }

        source.Dispose();
    }

    private void NotifySyntaxChanged()
    {
        OnPropertyChanged(nameof(ContentsSyntax));
    }

    private void NotifyContentsFindNavigationChanged()
    {
        OnPropertyChanged(nameof(CanFindPreviousInContents));
        OnPropertyChanged(nameof(CanFindNextInContents));
    }

    private void ReleaseContents()
    {
        ++_contentsGeneration;
        CancelContentsLoad();
        CancelSyntaxLoad();
        ++_syntaxGeneration;
        _contentsSyntax = null;
        _contentsFilePath = string.Empty;
        _contentsFileOid = string.Empty;
        _contentsFileLines = 0;
        _syntaxRevision = 0;
        _loadingHintTimer?.Stop();
        _showContentsLoading = false;
        DisposeBlame();
        _contentsLines = null;
        _contentsImages = null;
        _contentsEntries = [];
        _isContentsFolder = false;
        _isContentsLoading = false;
        _contentsMessage = string.Empty;
        _contentsNotice = string.Empty;
        ResetContentsFindMatch();
        _isContentsFindVisible = false;
        _contentsFindText = string.Empty;
        _contentsFindStatus = string.Empty;
        _currentContentsLine = 0;
        ContentsScrollRequested = null;
    }
}
