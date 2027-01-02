using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;
using Woodpile.Platform.Text;

namespace Woodpile.App.ViewModels;

/// <summary>The commits and changed files of one pinned comparison between two branches.</summary>
public sealed partial class BranchCompareViewModel : ViewModelBase, IDisposable
{
    private const string DiffTooLargeMessage = "Diff is too large to display.";
    private const string DiffTimedOutMessage = "Diff took too long. Try again.";

    private readonly RepoSession? _session;
    private readonly IUiDispatcher _ui;
    private readonly SyntaxService? _syntax;
    private readonly Func<bool> _filesAsTree;
    private readonly Func<string, string, CancellationToken, Task<string?>> _readMergeBase;
    private readonly Func<string, string, CancellationToken, IAsyncEnumerable<BranchCompareCommit>> _readCommits;
    private readonly Func<string, string, CancellationToken, Task<IReadOnlyList<FileChange>>> _readFileChanges;
    private readonly Func<string, string, string, string?, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>> _readFileDiff;
    private readonly Func<string, CancellationToken, Task<IReadOnlyList<FileChange>>> _readCommitFileChanges;
    private readonly Func<string, string, string?, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>> _readCommitFileDiff;
    private readonly Func<string, string, CommitFileItem, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>>? _readFileDiffForFile;
    private readonly Func<string, string, CancellationToken, Task<ConflictPreview?>>? _readConflicts;
    private readonly Func<string, Exception, string> _describeError;
    private readonly Func<PatchReadBudget> _createBudget;
    private readonly Func<DateTimeOffset> _clock;
    private readonly HashSet<string> _collapsedFolders = new(StringComparer.Ordinal);
    private readonly HashSet<string> _previewCollapsedFolders = new(StringComparer.Ordinal);
    private CancellationTokenSource? _loadCancellation;
    private CancellationTokenSource? _previewCancellation;
    private CancellationTokenSource? _diffCancellation;
    private CommitFileTree? _tree;
    private CommitFileItem? _selectedFile;
    private StaleContentTimer? _staleDiff;
    private string? _nextDiffHeader;
    private string? _mergeBase;
    private BranchCompareCommitItem? _previewCommit;
    private IReadOnlyList<CommitFileItem> _branchFileItems = [];
    private string? _branchSelectedPath;
    private bool _isUnrelatedHistory;
    private bool _previewLoading;
    private bool _previewLoaded;
    private bool _isDiffStale;
    private bool _diffLoaded;
    private bool _suppressFileSelection;
    private bool _started;
    private long _loadVersion;
    private long _previewVersion;
    private long _diffVersion;
    private bool _disposed;

    public BranchCompareViewModel(
        RepoSession session,
        IUiDispatcher ui,
        SyntaxService syntax,
        FileLog? fileLog,
        DiffDisplayViewModel diff,
        string currentLabel,
        string currentSha,
        string selectedLabel,
        string selectedSha,
        Func<bool> filesAsTree)
        : this(
            session,
            ui,
            syntax,
            fileLog,
            diff,
            currentLabel,
            currentSha,
            selectedLabel,
            selectedSha,
            filesAsTree,
            readMergeBase: (current, selected, token) =>
                new BranchCompareOps(session.Runner).ReadMergeBaseAsync(session.RepoPath, current, selected, token),
            readCommits: (current, selected, token) =>
                new BranchCompareOps(session.Runner).ReadCommitsAsync(session.RepoPath, current, selected, token),
            readFileChanges: (baseSha, selected, token) =>
                new BranchCompareOps(session.Runner).ReadFileChangesAsync(session.RepoPath, baseSha, selected, token),
            readFileDiff: (baseSha, selected, path, oldPath, whitespace, budget, token) =>
                new BranchCompareOps(session.Runner).ReadFileDiffAsync(
                    session.RepoPath, baseSha, selected, path, oldPath, whitespace, budget, token),
            readCommitFileChanges: (sha, token) => session.ReadCommitFileChangesAsync(sha, token),
            readCommitFileDiff: (sha, path, oldPath, whitespace, budget, token) =>
                new FileHistoryOps(session.Runner).ReadCommitDiffBoundedAsync(
                    session.RepoPath, sha, budget, path, oldPath, whitespace, token),
            readFileDiffForFile: (baseSha, selected, file, whitespace, budget, token) =>
                file.Change is { } change
                    ? new BranchCompareOps(session.Runner).ReadFileDiffAsync(
                        session.RepoPath,
                        baseSha,
                        selected,
                        change,
                        whitespace,
                        budget,
                        token)
                    : new BranchCompareOps(session.Runner).ReadFileDiffAsync(
                        session.RepoPath,
                        baseSha,
                        selected,
                        file.Path,
                        file.OldPath,
                        file.Status,
                        whitespace,
                        budget,
                        token),
            readConflicts: (current, selected, token) =>
                new ConflictPreviewOps(session.Runner).TryReadAsync(session.RepoPath, current, selected, token))
    {
    }

    internal BranchCompareViewModel(
        RepoSession? session,
        IUiDispatcher ui,
        SyntaxService? syntax,
        FileLog? fileLog,
        DiffDisplayViewModel diff,
        string currentLabel,
        string currentSha,
        string selectedLabel,
        string selectedSha,
        Func<bool> filesAsTree,
        Func<string, string, CancellationToken, Task<string?>> readMergeBase,
        Func<string, string, CancellationToken, IAsyncEnumerable<BranchCompareCommit>> readCommits,
        Func<string, string, CancellationToken, Task<IReadOnlyList<FileChange>>> readFileChanges,
        Func<string, string, string, string?, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>> readFileDiff,
        Func<string, CancellationToken, Task<IReadOnlyList<FileChange>>> readCommitFileChanges,
        Func<string, string, string?, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>> readCommitFileDiff,
        Func<string, Exception, string>? describeError = null,
        Func<PatchReadBudget>? createBudget = null,
        Func<DateTimeOffset>? clock = null,
        Func<string, string, CommitFileItem, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>>? readFileDiffForFile = null,
        Func<string, string, CancellationToken, Task<ConflictPreview?>>? readConflicts = null)
    {
        _session = session;
        _ui = ui;
        _syntax = syntax;
        _filesAsTree = filesAsTree;
        _readMergeBase = readMergeBase;
        _readCommits = readCommits;
        _readFileChanges = readFileChanges;
        _readFileDiff = readFileDiff;
        _readCommitFileChanges = readCommitFileChanges;
        _readCommitFileDiff = readCommitFileDiff;
        _readFileDiffForFile = readFileDiffForFile;
        _readConflicts = readConflicts;
        _describeError = describeError ?? ((summary, exception) => UiErrors.Failed(fileLog, summary, exception));
        _createBudget = createBudget ?? (() => LargeDiffState.CreateBudget(showsAll: false));
        _clock = clock ?? (() => DateTimeOffset.Now);
        Diff = diff;
        CurrentLabel = currentLabel;
        CurrentSha = currentSha;
        SelectedLabel = selectedLabel;
        SelectedSha = selectedSha;
        CurrentShortSha = ShaText.ShortSha(currentSha);
        SelectedShortSha = ShaText.ShortSha(selectedSha);
        Diff.PropertyChanged += OnDiffPropertyChanged;
    }

    public DiffDisplayViewModel Diff { get; }

    public LargeDiffState LargeDiff { get; } = new();

    partial void OnDiffLinesChanged(IReadOnlyList<DiffLine>? value)
    {
        if (value is null)
        {
            DiffImages = null;
            LargeDiff.Notice = null;
        }
    }

    public string CurrentLabel { get; }

    public string CurrentSha { get; }

    public string SelectedLabel { get; }

    public string SelectedSha { get; }

    public string CurrentShortSha { get; }

    public string SelectedShortSha { get; }

    public string ComparisonTitle => $"{CurrentLabel}...{SelectedLabel}";

    public string PinnedText =>
        $"{CurrentLabel} {CurrentShortSha} \u00b7 {SelectedLabel} {SelectedShortSha}";

    public string CurrentSectionTitle => $"Only in {CurrentLabel}";

    public string SelectedSectionTitle => $"Only in {SelectedLabel}";

    public string CurrentCountText => CommitCount(CurrentCommits.Count);

    public string SelectedCountText => CommitCount(SelectedCommits.Count);

    public string CurrentEmptyText => IsLoading ? "Loading commits..." : $"No commits only in {CurrentLabel}.";

    public string SelectedEmptyText => IsLoading ? "Loading commits..." : $"No commits only in {SelectedLabel}.";

    public string FileCountText => ChangedFiles.Count == 1 ? "1 file" : $"{ChangedFiles.Count} files";

    public bool IsPreviewingCommit => _previewCommit is not null;

    public string FilesTitle => _previewCommit is { } commit ? $"Changes in {commit.ShortSha}" : "Changed files";

    public string FilesTitleTooltip => _previewCommit is { } commit ? $"{commit.ShortSha} {commit.Subject}" : "Changed files";

    public bool HasCurrentCommits => CurrentCommits.Count > 0;

    public bool HasSelectedCommits => SelectedCommits.Count > 0;

    public bool HasFiles => FileRows is { Count: > 0 };

    public bool ShowFilesEmptyHint => !HasFiles;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool HasMergeBase => _mergeBase is not null;

    public bool IsUnrelatedHistory => _isUnrelatedHistory;

    internal string? MergeBaseSha => _mergeBase;

    public event Action<string>? CommitActivated;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrentCommits))]
    [NotifyPropertyChangedFor(nameof(CurrentCountText))]
    private ObservableCollection<BranchCompareCommitItem> _currentCommits = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedCommits))]
    [NotifyPropertyChangedFor(nameof(SelectedCountText))]
    private ObservableCollection<BranchCompareCommitItem> _selectedCommits = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FileCountText))]
    private IReadOnlyList<CommitFileItem> _changedFiles = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFiles))]
    [NotifyPropertyChangedFor(nameof(ShowFilesEmptyHint))]
    private TreeRowsSource<ITreeRow>? _fileRows;

    [ObservableProperty]
    private ITreeRow? _selectedFileRow;

    [ObservableProperty]
    private string _filesEmptyText = "Loading...";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _errorMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentEmptyText))]
    [NotifyPropertyChangedFor(nameof(SelectedEmptyText))]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isDiffLoading;

    [ObservableProperty]
    private string _diffHeader = "Select a file";

    [ObservableProperty]
    private IReadOnlyList<DiffLine>? _diffLines;

    [ObservableProperty]
    private string? _diffHiddenNotice;

    [ObservableProperty]
    private IReadOnlyList<ImageComparison>? _diffImages;

    [ObservableProperty]
    private string _diffPlaceholderText = "Loading comparison...";

    [ObservableProperty]
    private bool _hasDiffPlaceholder = true;

    public void Start()
    {
        if (_disposed || _started)
        {
            return;
        }

        _started = true;
        _ui.Observe(LoadAsync(), "Compare branches");
    }

    public async Task LoadAsync()
    {
        if (_disposed)
        {
            return;
        }

        CancellationSources.CancelAndDispose(ref _loadCancellation);
        CancellationSources.CancelAndDispose(ref _previewCancellation);
        CancellationSources.CancelAndDispose(ref _diffCancellation);
        var cancellation = new CancellationTokenSource();
        _loadCancellation = cancellation;
        var token = cancellation.Token;
        var version = ++_loadVersion;
        _previewVersion++;
        _diffVersion++;
        _staleDiff?.Stop();
        _isDiffStale = false;
        _selectedFile = null;
        _diffLoaded = false;
        _previewCommit = null;
        _previewLoading = false;
        _previewLoaded = false;
        _branchFileItems = [];
        _branchSelectedPath = null;
        _previewCollapsedFolders.Clear();
        NotifyFilesHeaderChanged();
        _isUnrelatedHistory = false;
        _mergeBase = null;
        _tree = null;

        IsLoading = true;
        ErrorMessage = null;
        IsDiffLoading = false;
        DiffLines = null;
        DiffHiddenNotice = null;
        DiffHeader = "Select a file";
        SetPlaceholder("Loading comparison...", true);
        FilesEmptyText = "Loading files...";
        ConflictFiles = [];
        ChangedFiles = [];
        FileRows = null;
        _suppressFileSelection = true;
        try
        {
            SelectedFileRow = null;
        }
        finally
        {
            _suppressFileSelection = false;
        }

        CurrentCommits = [];
        SelectedCommits = [];

        try
        {
            var mergeBase = await _readMergeBase(CurrentSha, SelectedSha, token);
            token.ThrowIfCancellationRequested();
            var now = _clock();
            var current = new List<BranchCompareCommitItem>();
            var selected = new List<BranchCompareCommitItem>();
            await foreach (var entry in _readCommits(CurrentSha, SelectedSha, token).WithCancellation(token))
            {
                token.ThrowIfCancellationRequested();
                var item = new BranchCompareCommitItem(
                    entry.Commit.Sha,
                    entry.Commit.ShortSha,
                    entry.Commit.Subject,
                    entry.Commit.AuthorName,
                    RelativeDateFormatter.Format(entry.Commit.AuthorDate, now),
                    entry.IsEquivalent);
                if (entry.Side == BranchCompareSide.Current)
                {
                    current.Add(item);
                }
                else
                {
                    selected.Add(item);
                }
            }

            token.ThrowIfCancellationRequested();
            IReadOnlyList<FileChange>? changes = null;
            if (mergeBase is not null)
            {
                changes = await _readFileChanges(mergeBase, SelectedSha, token);
                token.ThrowIfCancellationRequested();
            }

            await _ui.InvokeAsync(() => PublishLoad(version, mergeBase, current, selected, changes, token));
            if (mergeBase is not null)
            {
                await LoadConflictsAsync(version, token);
            }
        }
        catch (OperationCanceledException exception)
        {
            if (!token.IsCancellationRequested)
            {
                await PublishLoadErrorAsync(version, exception, token);
            }
        }
        catch (Exception exception) when (IsExpectedLoadFailure(exception))
        {
            await PublishLoadErrorAsync(version, exception, token);
        }
    }

    private async Task PublishLoadErrorAsync(long version, Exception exception, CancellationToken token)
    {
        if (token.IsCancellationRequested || _disposed)
        {
            return;
        }

        await _ui.InvokeAsync(() =>
        {
            if (_disposed || version != _loadVersion || token.IsCancellationRequested)
            {
                return;
            }

            IsLoading = false;
            ErrorMessage = _describeError("Could not compare the branches. Try again.", exception);
            FilesEmptyText = "No files to show.";
            IsDiffLoading = false;
            DiffLines = null;
            DiffHiddenNotice = null;
            DiffHeader = "Compare branches";
            SetPlaceholder("No comparison to show.", true);
        });
    }

    private void PublishLoad(
        long version,
        string? mergeBase,
        IReadOnlyList<BranchCompareCommitItem> current,
        IReadOnlyList<BranchCompareCommitItem> selected,
        IReadOnlyList<FileChange>? changes,
        CancellationToken token)
    {
        if (_disposed || version != _loadVersion || token.IsCancellationRequested)
        {
            return;
        }

        IsLoading = false;
        ErrorMessage = null;
        _mergeBase = mergeBase;
        _isUnrelatedHistory = mergeBase is null;
        CurrentCommits = new ObservableCollection<BranchCompareCommitItem>(current);
        SelectedCommits = new ObservableCollection<BranchCompareCommitItem>(selected);
        var fileItems = changes is null ? [] : changes.Select(ToFileItem).ToList();
        ChangedFiles = fileItems;
        _branchFileItems = fileItems;
        _branchSelectedPath = null;

        if (mergeBase is null)
        {
            _tree = null;
            ClearSelectedFileRow();
            FileRows = null;
            FilesEmptyText = "No files to compare: the branches have no common history.";
            _selectedFile = null;
            _diffLoaded = false;
            CancelDiff();
            IsDiffLoading = false;
            DiffLines = null;
            DiffHiddenNotice = null;
            DiffHeader = "No common history";
            SetPlaceholder("The branches have no common history.", true);
            return;
        }

        if (fileItems.Count == 0)
        {
            _tree = null;
            ClearSelectedFileRow();
            FileRows = null;
            FilesEmptyText = $"No files changed on {SelectedLabel} since the merge base.";
            _selectedFile = null;
            _diffLoaded = false;
            CancelDiff();
            IsDiffLoading = false;
            DiffLines = null;
            DiffHiddenNotice = null;
            DiffHeader = "Select a file";
            SetPlaceholder("No files to compare.", true);
            return;
        }

        _collapsedFolders.Clear();
        var tree = new CommitFileTree(fileItems, _filesAsTree(), _collapsedFolders);
        _tree = tree;
        _suppressFileSelection = true;
        try
        {
            FileRows = tree.Rows;
            SelectedFileRow = tree.FirstFileRow;
        }
        finally
        {
            _suppressFileSelection = false;
        }

        FilesEmptyText = string.Empty;
        _selectedFile = null;
        _diffLoaded = false;
        SetDiffFile(tree.FirstFileRow?.File);
    }

    private void ClearSelectedFileRow()
    {
        _suppressFileSelection = true;
        try
        {
            SelectedFileRow = null;
        }
        finally
        {
            _suppressFileSelection = false;
        }
    }

    private static CommitFileItem ToFileItem(FileChange change) => new(
        change.Path,
        change.OldPath,
        $"{FileStatusName.Letter(change.Status)}  {change.Path}",
        change.Status)
    {
        BlobOid = change.NewOid,
        Kind = change.NewMode switch
        {
            "160000" => TreeEntryKind.Submodule,
            "120000" => TreeEntryKind.Symlink,
            _ => TreeEntryKind.Blob,
        },
        Mode = change.NewMode,
        Change = change,
    };

    private static string CommitCount(int count) => count == 1 ? "1 commit" : $"{count} commits";

    private void SetPlaceholder(string text, bool visible)
    {
        DiffPlaceholderText = text;
        HasDiffPlaceholder = visible;
    }

    private void CancelDiff()
    {
        _staleDiff?.Stop();
        _isDiffStale = false;
        CancellationSources.CancelAndDispose(ref _diffCancellation);
        _diffVersion++;
    }

    partial void OnSelectedFileRowChanged(ITreeRow? value)
    {
        if (_suppressFileSelection || _disposed)
        {
            return;
        }

        SetDiffFile((value as CommitFileRow)?.File);
    }

    public void ActivateCommit(BranchCompareCommitItem commit)
    {
        if (_disposed || string.IsNullOrEmpty(commit.Sha))
        {
            return;
        }

        CommitActivated?.Invoke(commit.Sha);
    }

    public void PreviewCommit(BranchCompareCommitItem commit)
    {
        if (_disposed || string.IsNullOrEmpty(commit.Sha))
        {
            return;
        }

        if (_previewCommit is { } current
            && string.Equals(current.Sha, commit.Sha, StringComparison.Ordinal)
            && (_previewLoading || _previewLoaded))
        {
            return;
        }

        CancellationSources.CancelAndDispose(ref _previewCancellation);
        var cancellation = new CancellationTokenSource();
        _previewCancellation = cancellation;
        var token = cancellation.Token;
        var version = ++_previewVersion;
        CancelDiff();
        _previewCommit = commit;
        _previewLoading = true;
        _previewLoaded = false;
        _previewCollapsedFolders.Clear();
        NotifyFilesHeaderChanged();

        _tree = null;
        _selectedFile = null;
        _diffLoaded = false;
        ChangedFiles = [];
        FileRows = null;
        _suppressFileSelection = true;
        try
        {
            SelectedFileRow = null;
        }
        finally
        {
            _suppressFileSelection = false;
        }

        FilesEmptyText = "Loading files...";
        IsDiffLoading = false;
        DiffLines = null;
        DiffHiddenNotice = null;
        DiffHeader = "Select a file";
        SetPlaceholder("Loading changes...", true);
        _ui.Observe(LoadPreviewAsync(commit, version, token), "Compare branches commit preview");
    }

    public void ShowBranchChanges()
    {
        if (_disposed || _previewCommit is null)
        {
            return;
        }

        CancellationSources.CancelAndDispose(ref _previewCancellation);
        _previewVersion++;
        _previewCommit = null;
        _previewLoading = false;
        _previewLoaded = false;
        NotifyFilesHeaderChanged();
        CancelDiff();
        _tree = null;
        _selectedFile = null;
        _diffLoaded = false;
        IsDiffLoading = false;
        DiffLines = null;
        DiffHiddenNotice = null;
        ClearSelectedFileRow();

        var fileItems = _branchFileItems;
        ChangedFiles = fileItems;
        if (_mergeBase is null)
        {
            FileRows = null;
            FilesEmptyText = "No files to compare: the branches have no common history.";
            DiffHeader = "No common history";
            SetPlaceholder("The branches have no common history.", true);
            return;
        }

        if (fileItems.Count == 0)
        {
            FileRows = null;
            FilesEmptyText = $"No files changed on {SelectedLabel} since the merge base.";
            DiffHeader = "Select a file";
            SetPlaceholder("No files to compare.", true);
            return;
        }

        var tree = new CommitFileTree(fileItems, _filesAsTree(), _collapsedFolders);
        _tree = tree;
        var preferred = _branchSelectedPath is null
            ? null
            : tree.Rows.Cast<ITreeRow>().OfType<CommitFileRow>()
                .FirstOrDefault(row => string.Equals(row.File.Path, _branchSelectedPath, StringComparison.Ordinal));
        var target = preferred ?? tree.FirstFileRow;
        _suppressFileSelection = true;
        try
        {
            FileRows = tree.Rows;
            SelectedFileRow = target;
        }
        finally
        {
            _suppressFileSelection = false;
        }

        FilesEmptyText = string.Empty;
        SetDiffFile(target?.File);
    }

    private async Task LoadPreviewAsync(BranchCompareCommitItem commit, long version, CancellationToken token)
    {
        try
        {
            var changes = await _readCommitFileChanges(commit.Sha, token);
            token.ThrowIfCancellationRequested();
            if (version != _previewVersion)
            {
                return;
            }

            await _ui.InvokeAsync(() => PublishPreviewLoad(version, commit, changes, token));
        }
        catch (OperationCanceledException exception)
        {
            if (!token.IsCancellationRequested)
            {
                await PublishPreviewErrorAsync(version, exception, token);
            }
        }
        catch (Exception exception) when (IsExpectedLoadFailure(exception))
        {
            await PublishPreviewErrorAsync(version, exception, token);
        }
    }

    private void PublishPreviewLoad(
        long version,
        BranchCompareCommitItem commit,
        IReadOnlyList<FileChange> changes,
        CancellationToken token)
    {
        if (_disposed || version != _previewVersion || token.IsCancellationRequested
            || _previewCommit is null
            || !string.Equals(_previewCommit.Sha, commit.Sha, StringComparison.Ordinal))
        {
            return;
        }

        _previewLoading = false;
        _previewLoaded = true;
        var fileItems = changes.Select(ToFileItem).ToList();
        ChangedFiles = fileItems;
        if (fileItems.Count == 0)
        {
            _tree = null;
            ClearSelectedFileRow();
            FileRows = null;
            FilesEmptyText = "No file changes in this commit.";
            _selectedFile = null;
            _diffLoaded = false;
            CancelDiff();
            IsDiffLoading = false;
            DiffLines = null;
            DiffHiddenNotice = null;
            DiffHeader = "No file changes";
            SetPlaceholder("No file changes in this commit.", true);
            return;
        }

        var tree = new CommitFileTree(fileItems, _filesAsTree(), _previewCollapsedFolders);
        _tree = tree;
        _suppressFileSelection = true;
        try
        {
            FileRows = tree.Rows;
            SelectedFileRow = tree.FirstFileRow;
        }
        finally
        {
            _suppressFileSelection = false;
        }

        FilesEmptyText = string.Empty;
        _selectedFile = null;
        _diffLoaded = false;
        SetDiffFile(tree.FirstFileRow?.File);
    }

    private Task PublishPreviewErrorAsync(long version, Exception exception, CancellationToken token) =>
        _ui.InvokeAsync(() =>
        {
            if (_disposed || version != _previewVersion || token.IsCancellationRequested)
            {
                return;
            }

            _previewLoading = false;
            _previewLoaded = false;
            var message = _describeError("Could not load the commit changes. Try again.", exception);
            _tree = null;
            ClearSelectedFileRow();
            ChangedFiles = [];
            FileRows = null;
            FilesEmptyText = message;
            _selectedFile = null;
            _diffLoaded = false;
            CancelDiff();
            IsDiffLoading = false;
            DiffLines = null;
            DiffHiddenNotice = null;
            DiffHeader = "Commit changes";
            SetPlaceholder(message, true);
        });

    private void NotifyFilesHeaderChanged()
    {
        OnPropertyChanged(nameof(IsPreviewingCommit));
        OnPropertyChanged(nameof(FilesTitle));
        OnPropertyChanged(nameof(FilesTitleTooltip));
    }

    public void SetFolderExpanded(FileFolderRow folder, bool expanded)
    {
        if (_disposed || _tree is not { } tree)
        {
            return;
        }

        var selected = SelectedFileRow;
        _suppressFileSelection = true;
        try
        {
            tree.SetExpanded(folder, expanded);
            var visible = tree.VisibleSelection(selected is null ? [] : [selected], folder);
            SelectedFileRow = visible.FirstOrDefault();
        }
        finally
        {
            _suppressFileSelection = false;
        }

        SetDiffFile((SelectedFileRow as CommitFileRow)?.File);
    }

    public void ToggleFolder(FileFolderRow folder) => SetFolderExpanded(folder, !folder.IsExpanded);

    private void SetDiffFile(CommitFileItem? file)
    {
        if (_disposed)
        {
            return;
        }

        var isPreview = _previewCommit is not null;
        if (file is null || (!isPreview && _mergeBase is null))
        {
            CancelDiff();
            _selectedFile = null;
            _diffLoaded = false;
            IsDiffLoading = false;
            DiffLines = null;
            DiffHiddenNotice = null;
            DiffHeader = !isPreview && _isUnrelatedHistory ? "No common history" : "Select a file";
            SetPlaceholder(
                !isPreview && _isUnrelatedHistory
                    ? "The branches have no common history."
                    : "Select a file to see its diff.",
                true);
            return;
        }

        if (!isPreview)
        {
            _branchSelectedPath = file.Path;
        }

        if (Equals(_selectedFile, file) && _diffLoaded)
        {
            return;
        }

        _selectedFile = file;
        StartFileDiffLoad(file);
    }

    private void StartFileDiffLoad(CommitFileItem file)
    {
        CancellationSources.CancelAndDispose(ref _diffCancellation);
        var cancellation = new CancellationTokenSource();
        _diffCancellation = cancellation;
        var token = cancellation.Token;
        var version = ++_diffVersion;
        _diffLoaded = false;
        IsDiffLoading = true;
        _staleDiff ??= new StaleContentTimer(_ui, ClearStaleDiff);
        _nextDiffHeader = file.DisplayPath;
        var keepOld = DiffLines is { Count: > 0 } && !HasDiffPlaceholder;
        if (keepOld)
        {
            _isDiffStale = true;
            SetPlaceholder(string.Empty, false);
        }
        else
        {
            _isDiffStale = false;
            DiffHiddenNotice = null;
            DiffLines = null;
            DiffHeader = file.DisplayPath;
            SetPlaceholder("Loading diff...", true);
        }

        _staleDiff.Start();
        var whitespace = Diff.Whitespace;
        var previewSha = _previewCommit?.Sha;
        var mergeBase = _mergeBase;
        LargeDiff.Begin($"{previewSha ?? mergeBase}\n{file.Path}", ReloadSelectedFileDiff);
        _ui.Observe(
            LoadFileDiffAsync(file, previewSha, mergeBase, version, whitespace, token),
            "Load branch compare diff");
    }

    private void ClearStaleDiff()
    {
        if (_disposed || !_isDiffStale)
        {
            return;
        }

        _isDiffStale = false;
        DiffHiddenNotice = null;
        DiffLines = null;
        if (IsDiffLoading)
        {
            DiffHeader = _nextDiffHeader ?? DiffHeader;
            SetPlaceholder("Loading diff...", true);
        }
        else
        {
            DiffHeader = _nextDiffHeader ?? "Select a file";
            SetPlaceholder("Select a file to see its diff.", true);
        }
    }

    private void ReloadSelectedFileDiff()
    {
        if (_disposed || _selectedFile is not { } file || (_previewCommit is null && _mergeBase is null))
        {
            return;
        }

        StartFileDiffLoad(file);
    }

    private void OnDiffPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (e.PropertyName is nameof(DiffDisplayViewModel.IgnoreLineEndingChanges)
            or nameof(DiffDisplayViewModel.IgnoreWhitespaceChanges))
        {
            ReloadSelectedFileDiff();
        }
    }

    private async Task LoadFileDiffAsync(
        CommitFileItem file,
        string? previewSha,
        string? mergeBase,
        long version,
        DiffWhitespace whitespace,
        CancellationToken token)
    {
        if (previewSha is null && mergeBase is null)
        {
            return;
        }

        try
        {
            using var budget = LargeDiff.Limit is null ? LargeDiffState.CreateBudget(showsAll: true) : _createBudget();
            Task<BoundedDiffResult> ReadAsync(DiffWhitespace mode) =>
                previewSha is not null
                    ? _readCommitFileDiff(previewSha, file.Path, file.OldPath, mode, budget, token)
                    : _readFileDiffForFile is { } readForFile
                        ? readForFile(mergeBase!, SelectedSha, file, mode, budget, token)
                        : _readFileDiff(mergeBase!, SelectedSha, file.Path, file.OldPath, mode, budget, token);
            var visible = await ReadAsync(whitespace);
            token.ThrowIfCancellationRequested();
            if (version != _diffVersion)
            {
                return;
            }

            if (StatusMessage(visible.Status) is { } visibleError)
            {
                await PublishDiffMessageAsync(version, file.DisplayPath, visibleError, token);
                return;
            }

            if (visible.Files.Any(diffFile => diffFile.IsTooLarge))
            {
                await PublishLargeDiffAsync(version, file.DisplayPath, token);
                return;
            }

            var visibleFiles = FilterDiffFiles(visible.Files, file);
            BoundedDiffResult? exact = null;
            IReadOnlyList<DiffFile>? exactFiles = null;
            if (whitespace != DiffWhitespace.Exact && visibleFiles.All(WhitespaceDiff.CanHide))
            {
                exact = await ReadAsync(DiffWhitespace.Exact);
                token.ThrowIfCancellationRequested();
                if (version != _diffVersion)
                {
                    return;
                }

                if (StatusMessage(exact.Status) is { } exactError)
                {
                    await PublishDiffMessageAsync(version, file.DisplayPath, exactError, token);
                    return;
                }

                exactFiles = FilterDiffFiles(exact.Files, file);
            }

            var built = FileHistoryDiffBuilder.Build(visibleFiles, exactFiles, singleFile: true);
            var picture = _session is not null && visibleFiles.Count == 1
                ? await ImagePreviewReader.ReadAsync(
                    _session.Runner, _session.RepoPath, visibleFiles[0], previewSha ?? SelectedSha, workingPath: null,
                    ImagePreviewReader.MaxBytes, token)
                : null;
            var lines = picture is not null && visibleFiles[0].IsBinary ? []
                : built.Lines.Count > 0 ? built.Lines
                : [new DiffLine(DiffLineKind.Message, null, null, "No changes for this file.")];
            if (built.Lines.Count > 0
                && built.Sources.Any(source => source is not null)
                && _syntax is not null
                && _session is not null)
            {
                var deadline = _staleDiff?.LimitFor(token) ?? Task.CompletedTask;
                lines = await _syntax.ColorAsync(
                    new SyntaxRepository(_session.RepoPath, _session.Runner),
                    onScreen: true,
                    deadline,
                    lines,
                    built.Sources,
                    token);
            }

            token.ThrowIfCancellationRequested();
            await _ui.InvokeAsync(() =>
            {
                if (_disposed || version != _diffVersion || token.IsCancellationRequested)
                {
                    return;
                }

                if (budget.IsTimedOut)
                {
                    ShowDiffMessage(file.DisplayPath, DiffTimedOutMessage);
                    return;
                }

                ShowDiff(file.DisplayPath, lines, built.HiddenNotice, picture is null ? null : [picture]);
            });
        }
        catch (OperationCanceledException exception)
        {
            if (!token.IsCancellationRequested)
            {
                await PublishDiffErrorAsync(version, file.DisplayPath, exception, token);
            }
        }
        catch (Exception exception) when (IsExpectedLoadFailure(exception))
        {
            await PublishDiffErrorAsync(version, file.DisplayPath, exception, token);
        }
    }

    private static bool IsExpectedLoadFailure(Exception exception) =>
        exception is Win32Exception
            or GitException
            or FormatException
            or InvalidOperationException
            or IOException
            or UnauthorizedAccessException;

    private Task PublishDiffErrorAsync(long version, string header, Exception exception, CancellationToken token) =>
        _ui.InvokeAsync(() =>
        {
            if (_disposed || version != _diffVersion || token.IsCancellationRequested)
            {
                return;
            }

            ShowDiff(
                header,
                [new DiffLine(DiffLineKind.Message, null, null, _describeError("Could not load the diff. Try again.", exception))]);
        });

    private static IReadOnlyList<DiffFile> FilterDiffFiles(IReadOnlyList<DiffFile> files, CommitFileItem file)
    {
        if (files.Count == 0)
        {
            return files;
        }

        var matching = files.Where(candidate => MatchesSelectedFile(candidate, file)).ToList();
        return matching.Count == 0 ? [] : matching;
    }

    private static bool MatchesSelectedFile(DiffFile candidate, CommitFileItem file)
    {
        var path = file.Path;
        if (file.Status is FileChangeStatus.Renamed or FileChangeStatus.Copied)
        {
            var oldPath = file.OldPath;
            return !string.IsNullOrEmpty(oldPath)
                && string.Equals(candidate.OldPath, oldPath, StringComparison.Ordinal)
                && string.Equals(candidate.NewPath, path, StringComparison.Ordinal)
                && (candidate.IsRenamed || !string.Equals(candidate.OldPath, candidate.NewPath, StringComparison.Ordinal));
        }

        return file.Status switch
        {
            FileChangeStatus.Added or FileChangeStatus.Untracked =>
                string.Equals(candidate.NewPath, path, StringComparison.Ordinal)
                && (candidate.IsNewFile || candidate.OldPath.Length == 0),
            FileChangeStatus.Deleted =>
                string.Equals(candidate.OldPath, path, StringComparison.Ordinal)
                && (candidate.IsDeletedFile || candidate.NewPath.Length == 0),
            FileChangeStatus.TypeChanged =>
                (string.Equals(candidate.OldPath, path, StringComparison.Ordinal)
                    && (string.Equals(candidate.NewPath, path, StringComparison.Ordinal) || candidate.NewPath.Length == 0))
                || (string.Equals(candidate.NewPath, path, StringComparison.Ordinal) && candidate.OldPath.Length == 0),
            _ =>
                string.Equals(candidate.OldPath, path, StringComparison.Ordinal)
                && string.Equals(candidate.NewPath, path, StringComparison.Ordinal),
        };
    }

    private static string? StatusMessage(BoundedDiffStatus status) => status switch
    {
        BoundedDiffStatus.LimitExceeded => DiffTooLargeMessage,
        BoundedDiffStatus.TimedOut => DiffTimedOutMessage,
        _ => null,
    };

    private Task PublishDiffMessageAsync(long version, string header, string message, CancellationToken token) =>
        _ui.InvokeAsync(() =>
        {
            if (_disposed || version != _diffVersion || token.IsCancellationRequested)
            {
                return;
            }

            ShowDiffMessage(header, message);
        });

    private Task PublishLargeDiffAsync(long version, string header, CancellationToken token) =>
        _ui.InvokeAsync(() =>
        {
            if (_disposed || version != _diffVersion || token.IsCancellationRequested)
            {
                return;
            }

            ShowDiff(header, []);
            LargeDiff.Notice = LargeDiffState.Message;
        });

    private void ShowDiffMessage(string header, string message) =>
        ShowDiff(header, [new DiffLine(DiffLineKind.Message, null, null, message)]);

    private void ShowDiff(
        string header,
        IReadOnlyList<DiffLine> lines,
        string? hiddenNotice = null,
        IReadOnlyList<ImageComparison>? images = null)
    {
        _staleDiff?.Stop();
        _isDiffStale = false;
        IsDiffLoading = false;
        _diffLoaded = true;
        if (!string.Equals(DiffHeader, header, StringComparison.Ordinal))
        {
            DiffLines = null;
        }

        DiffHeader = header;
        DiffHiddenNotice = hiddenNotice;
        DiffLines = lines;
        DiffImages = images;
        LargeDiff.Notice = null;
        SetPlaceholder(string.Empty, false);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Diff.PropertyChanged -= OnDiffPropertyChanged;
        CancellationSources.CancelAndDispose(ref _loadCancellation);
        CancellationSources.CancelAndDispose(ref _previewCancellation);
        CancellationSources.CancelAndDispose(ref _diffCancellation);
        _staleDiff?.Stop();
        _staleDiff = null;
        CommitActivated = null;
        _tree?.Rows.Release();
        _tree = null;
        _previewCommit = null;
        _previewLoading = false;
        _previewLoaded = false;
        _branchFileItems = [];
        _branchSelectedPath = null;
        _previewCollapsedFolders.Clear();
        NotifyFilesHeaderChanged();
        _suppressFileSelection = true;
        CurrentCommits = [];
        SelectedCommits = [];
        ChangedFiles = [];
        FileRows = null;
        SelectedFileRow = null;
        _selectedFile = null;
        DiffLines = null;
        DiffHiddenNotice = null;
        IsLoading = false;
        IsDiffLoading = false;
        HasDiffPlaceholder = false;
    }
}
