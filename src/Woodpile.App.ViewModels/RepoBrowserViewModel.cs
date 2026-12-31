using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Text;

namespace Woodpile.App.ViewModels;

/// <summary>
/// The model of one Browse files window. It listens to its tab until <see cref="Dispose"/>:
/// Dispose cancels the git calls, unsubscribes from the tab and drops the data.
/// </summary>
public sealed partial class RepoBrowserViewModel : INotifyPropertyChanged, IDisposable
{
    private const string AmbiguousInputMessage =
        "Ambiguous input: it is both a ref name and an object ID prefix. Choose the ref from the list, or enter a full ref name or full commit SHA.";

    private readonly RepoSession _session;
    private readonly RepoTreeOps _ops;
    private readonly RepoTreeCache _cache;
    private readonly IRepoBrowserHost _host;
    private readonly RepoBrowserDependencies? _dependencies;
    private readonly Func<string, Exception, string> _describeError;
    private readonly Action<Task> _observeBackground;
    private readonly Action<Task> _observeChild;
    private readonly Func<PathHistoryQuery, CancellationToken, IAsyncEnumerable<FileHistoryCommit>>? _historySource;
    private readonly Func<string, string?, string?, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>>? _commitDiff;
    private readonly Func<string, string, string?, string?, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>>? _comparisonDiff;
    private readonly string _repoName;
    private readonly CancellationTokenSource _lifetime = new();
    [SuppressMessage("Usage", "CA2213", Justification = "The load that gets the source disposes it when it ends. Dispose only cancels it.")]
    private CancellationTokenSource? _reload;
    private TaskCompletionSource? _loadFinished;
    private BrowserReference _published;
    private BrowserReference _requested;
    private bool _publishing;
    private DeferredRequest? _deferred;
    private readonly Func<BrowserReference, bool> _tryRekey;
    private readonly Action<BrowserReference> _activateExisting;
    private readonly Action<BrowserReference, long>? _activateExistingVersioned;
    private readonly Action<BrowserOpenRequest> _openRequest;
    private readonly Func<long>? _reserveRequestVersion;
    private readonly Func<string, CancellationToken, Task<string>> _resolve;
    private readonly Func<string, CancellationToken, Task<IReadOnlyList<TreeEntry>>> _list;
    private readonly Func<string, CancellationToken, Task<string>> _resolveTree;
    private readonly Func<string, CancellationToken, IAsyncEnumerable<string>> _listAllPaths;
    private int _generation;
    private long _intentVersion;
    private long _publicationVersion;
    private bool _disposed;
    private string _commitSha = string.Empty;
    private bool _isAvailable = true;
    private string _banner = string.Empty;

    public RepoBrowserViewModel(
        RepoSession session,
        RepoTreeCache cache,
        IRepoBrowserHost host,
        string repoName,
        string reference,
        Func<string, Exception, string>? describeError = null,
        Action<Task>? observeBackground = null,
        RepoBrowserDependencies? dependencies = null)
        : this(session, cache, host, repoName, BrowserReference.FromInitialReference(reference), describeError, observeBackground, dependencies: dependencies)
    {
    }

    public RepoBrowserViewModel(
        RepoSession session,
        RepoTreeCache cache,
        IRepoBrowserHost host,
        string repoName,
        BrowserReference reference,
        Func<string, Exception, string>? describeError = null,
        Action<Task>? observeBackground = null,
        Func<BrowserReference, bool>? tryRekey = null,
        Action<BrowserReference>? activateExisting = null,
        RepoBrowserDependencies? dependencies = null,
        Action<BrowserOpenRequest>? openRequest = null,
        Action<BrowserReference, long>? activateExistingVersioned = null,
        Func<long>? reserveRequestVersion = null)
    {
        _session = session;
        _readHealth = token => new RepositoryHealthOps(session.Runner).ReadAsync(session.RepoPath, token);
        _ops = new RepoTreeOps(session.Runner);
        _cache = cache;
        _host = host;
        _repoName = repoName;
        _published = reference;
        _requested = reference;
        _dependencies = dependencies;
        _historyFirstParent = dependencies?.HistoryFirstParent ?? false;
        _tryRekey = tryRekey ?? (_ => true);
        _activateExisting = activateExisting ?? (_ => { });
        _activateExistingVersioned = activateExistingVersioned;
        _openRequest = openRequest ?? (_ => { });
        _reserveRequestVersion = reserveRequestVersion;
        _resolve = (value, token) => _ops.ResolveCommitAsync(_session.RepoPath, value, token);
        _list = (value, token) => _ops.ListAsync(_session.RepoPath, value, token);
        _resolveTree = (value, token) => _ops.ResolveTreeAsync(_session.RepoPath, value, token);
        _listAllPaths = (tree, token) => _ops.ListAllPathsAsync(_session.RepoPath, tree, token);
        _filterUi = dependencies?.Ui;
        _readBlob = (oid, size, maxBytes, token) => _ops.ReadBlobAsync(_session.RepoPath, oid, size, maxBytes, token);
        _describeError = describeError ?? ((summary, _) => summary);
        _observeBackground = observeBackground ?? (_ => { });
        _observeChild = dependencies is { } services
            ? task => services.Ui.Observe(task, "Browse files contents")
            : _ => { };
        _host.RefsChanged += OnRefsChanged;
        _host.Closed += OnHostClosed;
        if (_dependencies is not null)
        {
            _dependencies.Syntax.SettingsChanged += OnSyntaxSettingsChanged;
        }
    }

    internal RepoBrowserViewModel(
        RepoSession session, RepoTreeCache cache, IRepoBrowserHost host, string repoName,
        BrowserReference reference, Func<BrowserReference, bool> tryRekey,
        Func<string, CancellationToken, Task<string>> resolve,
        Func<string, CancellationToken, Task<IReadOnlyList<TreeEntry>>> list,
        Action<BrowserReference>? activateExisting = null,
        Func<string, Exception, string>? describeError = null,
        Action<Task>? observeBackground = null,
        RepoBrowserDependencies? dependencies = null,
        Func<string, long, int, CancellationToken, Task<BlobContent>>? readBlob = null,
        Action<Task>? observeChild = null,
        Func<PathHistoryQuery, CancellationToken, IAsyncEnumerable<FileHistoryCommit>>? historySource = null,
        Func<CancellationToken, Task<RepositoryHealth>>? readHealth = null,
        Func<string, string?, string?, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>>? commitDiff = null,
        Func<string, string, string?, string?, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>>? comparisonDiff = null,
        Action<BrowserOpenRequest>? openRequest = null,
        Action<BrowserReference, long>? activateExistingVersioned = null,
        Func<long>? reserveRequestVersion = null,
        Func<string, CancellationToken, Task<string>>? resolveTree = null,
        Func<string, CancellationToken, IAsyncEnumerable<string>>? listAllPaths = null,
        IUiDispatcher? ui = null)
        : this(
            session, cache, host, repoName, reference, describeError, observeBackground,
            tryRekey: tryRekey, activateExisting: activateExisting, dependencies: dependencies, openRequest: openRequest,
            activateExistingVersioned: activateExistingVersioned, reserveRequestVersion: reserveRequestVersion)
    {
        _resolve = resolve;
        _list = list;
        if (resolveTree is not null)
        {
            _resolveTree = resolveTree;
        }

        if (listAllPaths is not null)
        {
            _listAllPaths = listAllPaths;
        }

        if (ui is not null)
        {
            _filterUi = ui;
        }

        _historySource = historySource;
        _commitDiff = commitDiff;
        _comparisonDiff = comparisonDiff;
        if (readBlob is not null)
        {
            _readBlob = readBlob;
        }

        if (observeChild is not null)
        {
            _observeChild = observeChild;
        }

        if (readHealth is not null)
        {
            _readHealth = readHealth;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event Action? RowsResetting;

    /// <summary>Raised when the tab of this window closes. The window closes itself.</summary>
    public event Action? CloseRequested;

    public string Reference => _published.Value;

    public string RefText => _published.IsSnapshot ? ShaText.ShortSha(Reference) :
        Reference.StartsWith("refs/heads/", StringComparison.Ordinal) ? Reference["refs/heads/".Length..] : Reference;

    public string RefTooltip => CommitSha.Length > 0 ? $"{Reference} ({CommitSha})" : Reference;

    public string Title => $"Browse: {_repoName} @ {RefText}";

    public string CommitSha => _commitSha;

    public string ShortSha => ShaText.ShortSha(_commitSha);

    public bool IsAvailable => _isAvailable;

    public string Banner
    {
        get => _banner;
        private set
        {
            _bannerFromSelection = false;
            if (SetField(ref _banner, value))
            {
                OnPropertyChanged(nameof(HasBanner));
            }
        }
    }

    public bool HasBanner => _banner.Length > 0;

    public Task InitializeAsync() =>
        RequestAsync(_requested, RepoBrowserHistoryChange.Initial, restore: null);

    public Task RefreshAsync() => RequestAsync(_deferred?.Reference ?? _requested);

    public Task SelectReferenceAsync(BrowserReference reference) => RequestAsync(reference);

    public IReadOnlyList<string> PickerRefs => _host.GetBrowserRefs()?
        .Where(item => item.Kind is RefKind.LocalBranch or RefKind.RemoteBranch or RefKind.Tag)
        .Select(FullRefName)
        .OrderBy(name => name, StringComparer.Ordinal)
        .ToArray() ?? [];

    public string PickerHint => _host.GetBrowserRefs() is null ? "Reading refs…" : "Select a ref or enter a SHA or expression.";

    public void UpdatePickerRefs()
    {
        OnPropertyChanged(nameof(PickerRefs));
        OnPropertyChanged(nameof(PickerHint));
    }

    public Task<bool> SelectInputAsync(string input)
    {
        input = input.Trim();
        if (input.Length == 0)
        {
            RejectInput("Enter a ref or commit.");
            return Task.FromResult(false);
        }

        var operatorIndex = input.IndexOfAny(['^', '~', ':']);
        var reflogIndex = input.IndexOf("@{", StringComparison.Ordinal);
        if (reflogIndex >= 0 && (operatorIndex < 0 || reflogIndex < operatorIndex))
        {
            operatorIndex = reflogIndex;
        }
        var baseName = operatorIndex < 0 ? input : input[..operatorIndex];
        if (input.StartsWith("refs/", StringComparison.Ordinal) && operatorIndex < 0)
        {
            return SelectInputReferenceAsync(BrowserReference.Named(input));
        }

        if (baseName.Length is >= 4 and <= 64 && baseName.All(Uri.IsHexDigit))
        {
            return SelectInputReferenceAsync(BrowserReference.HexInput(input, baseName));
        }

        var refs = _host.GetBrowserRefs();
        if (refs is null)
        {
            RejectInput("Refs are still loading. Try again when they are available.");
            return Task.FromResult(false);
        }

        var matches = FindShortRefs(refs, baseName);
        if (matches.Length > 1 || (baseName == "HEAD" && matches.Length > 0))
        {
            RejectInput("This name matches more than one ref. Enter the full ref name.");
            return Task.FromResult(false);
        }

        return SelectInputReferenceAsync(matches.Length == 1 && operatorIndex < 0
            ? BrowserReference.Named(matches[0])
            : BrowserReference.Expression(input));
    }

    private void RejectInput(string message, bool alreadyCounted = false)
    {
        if (_disposed)
        {
            return;
        }

        if (!alreadyCounted)
        {
            ++_intentVersion;
        }

        if (_publishing)
        {
            _deferred?.Completion.TrySetResult();
            _deferred = new DeferredRequest(_published,
                new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), message);
            return;
        }

        var generation = ++_generation;
        var previous = _reload;
        _reload = null;
        _loadFinished = null;
        _requested = _published;
        previous?.Cancel();
        CancelExpansions();
        if (!_disposed && generation == _generation)
        {
            Banner = message;
        }
    }

    private async Task<bool> SelectInputReferenceAsync(BrowserReference reference)
    {
        var intent = _intentVersion + 1;
        var publication = _publicationVersion;
        await RequestAsync(reference);
        return !_disposed && intent == _intentVersion && publication != _publicationVersion;
    }

    private static string[] FindShortRefs(IReadOnlyList<RefInfo> refs, string name) =>
        refs.Where(item => item.Kind is RefKind.LocalBranch or RefKind.RemoteBranch or RefKind.Tag)
            .Where(item => MatchesShortRef(item, name))
            .Select(FullRefName)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    private static string FullRefName(RefInfo item) => item.Kind switch
    {
        RefKind.LocalBranch => $"refs/heads/{item.Name}",
        RefKind.RemoteBranch => $"refs/remotes/{item.Name}",
        RefKind.Tag => $"refs/tags/{item.Name}",
        _ => throw new InvalidOperationException("Unsupported ref kind."),
    };

    private static bool MatchesShortRef(RefInfo item, string name)
    {
        var full = FullRefName(item);
        return string.Equals(item.Name, name, StringComparison.Ordinal)
            || string.Equals(full, $"refs/{name}", StringComparison.Ordinal)
            || string.Equals(full, $"refs/heads/{name}", StringComparison.Ordinal)
            || string.Equals(full, $"refs/tags/{name}", StringComparison.Ordinal)
            || string.Equals(full, $"refs/remotes/{name}", StringComparison.Ordinal)
            || string.Equals(full, $"refs/remotes/{name}/HEAD", StringComparison.Ordinal);
    }

    private Task RequestAsync(BrowserReference reference)
    {
        var reason = reference == _published ? RepoBrowserHistoryChange.Refresh : RepoBrowserHistoryChange.ContextChanged;
        var restore = reason == RepoBrowserHistoryChange.Refresh ? CaptureHistoryRestoreRequest() : null;
        return RequestAsync(reference, reason, restore);
    }

    private Task RequestAsync(
        BrowserReference reference,
        RepoBrowserHistoryChange reason,
        HistoryRestoreRequest? restore)
    {
        if (_disposed)
        {
            return Task.CompletedTask;
        }

        ++_intentVersion;
        if (_publishing)
        {
            _deferred?.Completion.TrySetResult();
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _deferred = new DeferredRequest(reference, completion, Reason: reason, Restore: restore);
            return completion.Task;
        }

        return LoadAsync(reference, reason, restore);
    }

    private async Task LoadAsync(
        BrowserReference reference,
        RepoBrowserHistoryChange reason,
        HistoryRestoreRequest? restore)
    {
        CancelFilterReveal();
        var requestVersion = _reserveRequestVersion?.Invoke() ?? 0;
        var generation = ++_generation;
        var previous = _reload;
        var current = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _reload = current;
        _loadFinished = finished;
        _requested = reference;
        var token = current.Token;
        var historyHandled = false;
        try
        {
            previous?.Cancel();
            CancelExpansions();
            if (!IsCurrent(generation, token))
            {
                return;
            }

            BeginHistoryTransaction(reason, generation, restore);

            string commit;
            var rows = new List<RepoTreeRow>();
            var resolvedReference = reference;
            try
            {
                if (reference.HexPrefix is { } prefix)
                {
                    var objectIdLength = await _ops.ReadObjectIdLengthAsync(_session.RepoPath, token).WaitAsync(token);
                    if (!IsCurrent(generation, token))
                    {
                        return;
                    }

                    if (prefix.Length == objectIdLength)
                    {
                        resolvedReference = BrowserReference.Expression(reference.Value);
                    }
                    else
                    {
                        var refs = _host.GetBrowserRefs();
                        if (refs is null)
                        {
                            _requested = _published;
                            Banner = "Refs are still loading. Try again when they are available.";
                            return;
                        }

                        var matches = FindShortRefs(refs, prefix);
                        var objectMatches = matches.Length == 1
                            && await _ops.HasObjectPrefixAsync(_session.RepoPath, prefix, token).WaitAsync(token);
                        if (!IsCurrent(generation, token))
                        {
                            return;
                        }

                        if (matches.Length > 1)
                        {
                            _requested = _published;
                            Banner = "This name matches more than one ref. Enter the full ref name.";
                            return;
                        }

                        if (objectMatches)
                        {
                            _requested = _published;
                            Banner = AmbiguousInputMessage;
                            return;
                        }

                        var suffix = reference.Value[prefix.Length..];
                        resolvedReference = matches.Length == 1
                            ? suffix.Length == 0 ? BrowserReference.Named(matches[0]) : BrowserReference.Expression(matches[0] + suffix)
                            : BrowserReference.Expression(reference.Value);
                    }
                }

                commit = await _resolve(resolvedReference.Value, token).WaitAsync(token);
                token.ThrowIfCancellationRequested();
                var root = RootTreeish(commit);
                int selection;
                do
                {
                    selection = _selectionVersion;
                    var expanded = new HashSet<string>(_expanded, StringComparer.Ordinal);
                    var path = _selectedPath;
                    while (path is not null && path.LastIndexOf('/') is var slash && slash >= 0)
                    {
                        path = path[..slash];
                        expanded.Add(path);
                    }

                    rows = [];
                    await AppendChildrenAsync(root, root, string.Empty, 0, rows, expanded, token);
                    token.ThrowIfCancellationRequested();
                }
                while (selection != _selectionVersion);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (IsExpected(exception))
            {
                if (exception is GitException && reference.Value.StartsWith("refs/heads/", StringComparison.Ordinal))
                {
                    try
                    {
                        var head = await _session.ReadHeadAsync(token);
                        if (IsCurrent(generation, token) && !head.IsDetached && head.Sha is null &&
                            reference.Value == $"refs/heads/{head.Branch}")
                        {
                            _historyTransactionActive = false;
                            historyHandled = true;
                            Publish(reference, string.Empty, [], reason, restore, requestVersion);
                            return;
                        }
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception headException) when (IsExpected(headException))
                    {
                        // The original failure describes the requested ref.
                    }
                }

                if (IsCurrent(generation, token))
                {
                    if (reference == _published)
                    {
                        _historyTransactionActive = false;
                        historyHandled = true;
                        PublishUnavailable(exception);
                    }
                    else
                    {
                        _requested = _published;
                        Banner = _describeError("Could not read the files of this ref.", exception);
                        _historyQuery = null;
                        _historyReference = null;
                        _pendingHistoryRestore = null;
                    }
                }

                return;
            }

            if (IsCurrent(generation, token))
            {
                var target = resolvedReference.IsExpression ? BrowserReference.Snapshot(commit) : resolvedReference;
                _requested = target;
                _historyTransactionActive = false;
                historyHandled = true;
                Publish(target, commit, rows, reason, restore, requestVersion);
            }
        }
        finally
        {
            var restoreCancelledRefresh = reason == RepoBrowserHistoryChange.Refresh
                && !historyHandled
                && _historyTransactionActive
                && _historyTransactionGeneration == generation
                && !_disposed;
            FinishHistoryTransaction(generation);
            if (restoreCancelledRefresh)
            {
                RestoreHistoryAfterCancelledRefresh();
            }

            if (ReferenceEquals(_reload, current))
            {
                _reload = null;
                _loadFinished = null;
            }

            current.Dispose();
            finished.TrySetResult();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ++_generation;
        _host.RefsChanged -= OnRefsChanged;
        _host.Closed -= OnHostClosed;
        if (_dependencies is not null)
        {
            _dependencies.Syntax.SettingsChanged -= OnSyntaxSettingsChanged;
        }

        CloseRequested = null;
        RowsResetting = null;
        var reload = _reload;
        _reload = null;
        _loadFinished?.TrySetResult();
        _loadFinished = null;
        _deferred?.Completion.TrySetResult();
        _deferred = null;
        reload?.Cancel();
        CancelLastChange();
        CancelExpansions();
        CancelAndDispose(_lifetime);
        ReleaseContents();
        ReleaseTree();
        ReleaseHistory();
        ReleaseFilter();
        PropertyChanged = null;
    }

    private void OnRefsChanged()
    {
        if (!_disposed)
        {
            UpdatePickerRefs();
        }

        if (!_disposed && !(_deferred?.Reference ?? _requested).IsSnapshot)
        {
            _observeBackground(RefreshAsync());
        }
    }

    private void OnHostClosed() => CloseRequested?.Invoke();

    private bool IsCurrent(int generation, CancellationToken token) =>
        !_disposed && !token.IsCancellationRequested && generation == _generation;

    private void Publish(
        BrowserReference reference,
        string commit,
        List<RepoTreeRow> rows,
        RepoBrowserHistoryChange reason,
        HistoryRestoreRequest? restore,
        long requestVersion)
    {
        _publishing = true;
        var published = false;
        try
        {
            if (!_tryRekey(reference))
            {
                _requested = _published;
                if (_activateExistingVersioned is { } activateVersioned)
                {
                    activateVersioned(reference, requestVersion);
                }
                else
                {
                    _activateExisting(reference);
                }

                return;
            }

            _published = reference;
            ++_publicationVersion;
            _isShallowForLastChange = false;
            _commitSha = commit;
            _isAvailable = true;
            _banner = string.Empty;
            _bannerFromSelection = false;
            PrepareRows(rows);
            ResetFilterForCommitChange();
            if (commit.Length == 0)
            {
                ClearFilterTextOnUnavailable();
            }
            published = true;
            NotifyPublication();
        }
        finally
        {
            if (published)
            {
                OnViewStateChanged(reason, restore);
            }

            _publishing = false;
            if (published)
            {
                ResumeFilterAfterPublication();
            }

            DrainDeferred();
        }
    }

    private void PublishUnavailable(Exception exception)
    {
        if (exception is not GitException && Directory.Exists(_session.RepoPath))
        {
            _describeError("Could not read the files of this ref.", exception);
        }

        _publishing = true;
        try
        {
            _commitSha = string.Empty;
            _isAvailable = false;
            _banner = !Directory.Exists(_session.RepoPath) || !Directory.Exists(_session.GitDir)
                ? "The repository is not available."
                : exception is GitException
                    ? $"The ref '{RefText}' was not found."
                    : "Could not read the files of this ref.";
            _bannerFromSelection = false;
            PrepareRows([]);
            ResetFilterForCommitChange();
            ClearFilterTextOnUnavailable();
            NotifyPublication();
        }
        finally
        {
            OnViewStateChanged(RepoBrowserHistoryChange.ContextChanged, restore: null);
            _publishing = false;
            DrainDeferred();
        }
    }

    private void NotifyPublication()
    {
        RowsResetting?.Invoke();
        Rows.NotifyReset();
        foreach (var name in new[] { nameof(Reference), nameof(RefText), nameof(RefTooltip), nameof(Title),
                     nameof(CommitSha), nameof(ShortSha), nameof(IsAvailable), nameof(CanFilterFiles), nameof(Banner), nameof(HasBanner),
                     nameof(SelectedRow), nameof(HasSelection), nameof(IsRootSelected), nameof(SelectedTitle),
                     nameof(SelectedDetails), nameof(Breadcrumbs), nameof(CurrentSelection), nameof(CanBlame),
                     nameof(CanShowFileActions), nameof(FileActionsToolTip),
                     nameof(DetailMode), nameof(IsContentsMode), nameof(IsHistoryMode), nameof(IsBlameMode),
                     nameof(TreeHint), nameof(HasTreeHint),
                     nameof(IsFilterActive), nameof(IsFilterLoading), nameof(FilterLoadingText),
                     nameof(HasFilterError), nameof(FilterErrorText), nameof(CanRetryFilter),
                     nameof(HasNoFilterMatches), nameof(FilterNoMatchText),
                     nameof(HasFilterMoreMatches), nameof(FilterMoreText),
                     nameof(FilterResults), nameof(HasFilterResults), nameof(FilterSelectedMatch),
                     nameof(FilterText) })
        {
            if (_disposed)
            {
                return;
            }

            OnPropertyChanged(name);
        }
    }

    private void DrainDeferred()
    {
        var deferred = _deferred;
        _deferred = null;
        if (deferred is not null)
        {
            _observeBackground(CompleteDeferredAsync(deferred));
        }
    }

    private async Task CompleteDeferredAsync(DeferredRequest deferred)
    {
        try
        {
            if (deferred.Error is { } error)
            {
                RejectInput(error, alreadyCounted: true);
            }
            else
            {
                if (!_disposed)
                {
                    await LoadAsync(deferred.Reference, deferred.Reason, deferred.Restore);
                }
            }
            deferred.Completion.TrySetResult();
        }
        catch (Exception exception)
        {
            deferred.Completion.TrySetException(exception);
        }
    }

    private sealed record DeferredRequest(
        BrowserReference Reference,
        TaskCompletionSource Completion,
        string? Error = null,
        RepoBrowserHistoryChange Reason = RepoBrowserHistoryChange.ContextChanged,
        HistoryRestoreRequest? Restore = null);

    private static bool IsExpected(Exception exception) =>
        exception is GitException or IOException or Win32Exception;

    private static void CancelAndDispose(CancellationTokenSource? source)
    {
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
        finally
        {
            source.Dispose();
        }
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(name);
        return true;
    }

    private void OnPropertyChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
