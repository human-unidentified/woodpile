namespace Woodpile.App.ViewModels;

public sealed partial class RepoBrowserViewModel
{
    private static readonly TimeSpan FilterDebounceDelay = TimeSpan.FromMilliseconds(150);
    private static readonly Comparison<string> FilterPathComparison = static (left, right) =>
    {
        var comparison = StringComparer.OrdinalIgnoreCase.Compare(left, right);
        return comparison != 0 ? comparison : StringComparer.Ordinal.Compare(left, right);
    };

    private readonly IUiDispatcher? _filterUi;
    private string _filterText = string.Empty;
    private IReadOnlyList<RepoFileMatch> _filterResults = [];
    private RepoFileMatch? _filterSelectedMatch;
    private bool _publishingFilterSelection;
    private bool _filterResultsReady;
    private bool _filterTruncated;
    private int _filterTotal;
    private FilterIndexState _filterIndexState;
    private string _filterIndexError = string.Empty;
    private string _filterTreeOid = string.Empty;
    private IReadOnlyList<string>? _filterPaths;
    private int _filterVersion;
    private int _filterIndexScope;
    private CancellationTokenSource? _filterIndexCancellation;
    private CancellationTokenSource? _filterApplyCancellation;
    private CancellationTokenSource? _filterRevealCancellation;
    private IUiTimer? _filterTimer;

    public string FilterText
    {
        get => _filterText;
        set
        {
            if (_disposed)
            {
                return;
            }

            value ??= string.Empty;
            if (value.Length > 0 && !CanFilterFiles)
            {
                return;
            }

            if (_filterText == value)
            {
                return;
            }

            _filterText = value;
            OnPropertyChanged(nameof(FilterText));
            OnFilterTextChanged();
        }
    }

    public bool IsFilterActive => !_disposed && _filterText.Length > 0;

    public bool CanFilterFiles => _isAvailable && _commitSha.Length > 0;

    public IReadOnlyList<RepoFileMatch> FilterResults => _filterResults;

    public bool HasFilterResults => _filterResults.Count > 0;

    public RepoFileMatch? FilterSelectedMatch
    {
        get => _filterSelectedMatch;
        set
        {
            if (_disposed || _publishingFilterSelection || ReferenceEquals(_filterSelectedMatch, value))
            {
                return;
            }

            _filterSelectedMatch = value;
            OnPropertyChanged(nameof(FilterSelectedMatch));
        }
    }

    public bool IsFilterLoading =>
        !_disposed
        && _filterText.Length > 0
        && !HasFilterError
        && (_filterIndexState is FilterIndexState.Resolving or FilterIndexState.Loading
            || (!_filterResultsReady && _filterResults.Count == 0));

    public string FilterLoadingText =>
        _filterIndexState is FilterIndexState.Resolving or FilterIndexState.Loading
            ? "Loading the file list..."
            : "Filtering...";

    public bool HasFilterError =>
        !_disposed && _filterText.Length > 0 && _filterIndexState == FilterIndexState.Failed && _filterIndexError.Length > 0;

    public string FilterErrorText => _filterIndexError;

    public bool CanRetryFilter => HasFilterError;

    public bool HasNoFilterMatches =>
        !_disposed
        && _filterText.Length > 0
        && !HasFilterError
        && !IsFilterLoading
        && _filterResultsReady
        && _filterResults.Count == 0;

    public string FilterNoMatchText => "No files match this filter.";

    public bool HasFilterMoreMatches => !_disposed && _filterText.Length > 0 && _filterTruncated && _filterResults.Count > 0;

    public string FilterMoreText =>
        _filterTruncated
            ? $"Showing the first {RepoFileFilter.ResultLimit} of {_filterTotal} matches. Type more to narrow the list."
            : string.Empty;

    public void ClearFilter()
    {
        if (_disposed)
        {
            return;
        }

        if (_filterText.Length > 0)
        {
            FilterText = string.Empty;
            return;
        }

        ++_filterVersion;
        CancelFilterApply();
        StopFilterTimer();
    }

    public void RetryFilter()
    {
        if (_disposed || _filterText.Length == 0 || _filterIndexState != FilterIndexState.Failed)
        {
            return;
        }

        CancelFilterIndex();
        _filterIndexError = string.Empty;
        _filterIndexState = FilterIndexState.Idle;
        _filterPaths = null;
        StartFilterIndexLoad();
        NotifyFilterViewChanged(listChanged: false);
    }

    public async Task<bool> ActivateFilterResultAsync(RepoFileMatch match)
    {
        ArgumentNullException.ThrowIfNull(match);
        if (_disposed || !IsFilterActive || !_filterResultsReady || _loadFinished is not null
            || !_filterResults.Any(item => ReferenceEquals(item, match)) || match.Path.Length == 0)
        {
            return false;
        }

        var path = match.Path;
        var sha = _commitSha;
        var generation = _generation;
        var detailModeVersion = _detailModeVersion;
        ClearFilter();
        var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _filterRevealCancellation = source;
        var result = await NavigateAsync(path, expectedKind: null, expectedReference: null, source.Token);
        if (ReferenceEquals(_filterRevealCancellation, source))
        {
            _filterRevealCancellation = null;
            source.Dispose();
        }

        if (_disposed || generation != _generation || sha != _commitSha
            || result != BrowserPathSelection.Exact)
        {
            return false;
        }

        if (detailModeVersion == _detailModeVersion && _selectedRow is { IsFolder: false })
        {
            DetailMode = BrowserDetailMode.Contents;
        }

        return true;
    }

    private void OnFilterTextChanged()
    {
        CancelFilterReveal();
        ++_filterVersion;
        CancelFilterApply();
        StopFilterTimer();
        if (_filterText.Length == 0)
        {
            _filterPaths = null;
            if (_filterIndexState == FilterIndexState.Ready)
            {
                _filterIndexState = FilterIndexState.Idle;
            }
            _filterResults = [];
            _filterSelectedMatch = null;
            _filterResultsReady = false;
            _filterTruncated = false;
            _filterTotal = 0;
            NotifyFilterViewChanged(listChanged: true);
            return;
        }

        _filterResultsReady = false;
        if (_filterIndexState == FilterIndexState.Idle)
        {
            StartFilterIndexLoad();
        }

        if (_filterIndexState == FilterIndexState.Ready && _filterPaths is not null)
        {
            ScheduleFilterApply();
        }

        NotifyFilterViewChanged(listChanged: false);
    }

    private void StartFilterIndexLoad()
    {
        if (_disposed || _filterText.Length == 0 || !_isAvailable || _commitSha.Length == 0
            || _filterIndexState != FilterIndexState.Idle)
        {
            return;
        }

        CancelFilterIndex();
        var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _filterIndexCancellation = source;
        _filterIndexState = FilterIndexState.Resolving;
        _filterIndexError = string.Empty;
        _observeChild(LoadFilterIndexAsync(_filterIndexScope, source));
    }

    private async Task LoadFilterIndexAsync(int scope, CancellationTokenSource source)
    {
        var token = source.Token;
        try
        {
            var treeOid = _filterTreeOid;
            if (treeOid.Length == 0)
            {
                treeOid = await _resolveTree(_commitSha, token).WaitAsync(token);
                token.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(treeOid))
                {
                    throw new InvalidDataException("Git returned no tree for this commit.");
                }

                var accepted = false;
                await RunOnFilterUiAsync(() =>
                {
                    if (_disposed || scope != _filterIndexScope || token.IsCancellationRequested)
                    {
                        return;
                    }

                    _filterTreeOid = treeOid;
                    if (_filterIndexState == FilterIndexState.Resolving)
                    {
                        _filterIndexState = FilterIndexState.Loading;
                    }

                    accepted = true;
                });
                if (!accepted)
                {
                    return;
                }
            }

            if (token.IsCancellationRequested)
            {
                return;
            }

            var paths = await _cache.GetPathListAsync(
                treeOid,
                cancellation => Task.Run(() => ReadFilterPathsAsync(treeOid, cancellation), cancellation),
                token);
            token.ThrowIfCancellationRequested();
            await RunOnFilterUiAsync(() =>
            {
                if (_disposed || scope != _filterIndexScope || token.IsCancellationRequested)
                {
                    return;
                }

                _filterPaths = _filterText.Length > 0 ? paths : null;
                _filterIndexState = _filterText.Length > 0 ? FilterIndexState.Ready : FilterIndexState.Idle;
                _filterIndexError = string.Empty;
                if (_filterText.Length > 0)
                {
                    ScheduleFilterApply();
                }

                NotifyFilterViewChanged(listChanged: false);
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            await RunOnFilterUiAsync(() =>
            {
                if (_disposed || scope != _filterIndexScope || token.IsCancellationRequested)
                {
                    return;
                }

                _filterPaths = null;
                _filterIndexState = FilterIndexState.Failed;
                _filterIndexError = _describeError("Could not read the file list. Try again.", exception);
                _filterResults = [];
                _filterSelectedMatch = null;
                _filterResultsReady = false;
                _filterTruncated = false;
                _filterTotal = 0;
                NotifyFilterViewChanged(listChanged: true);
            });
        }
        finally
        {
            if (ReferenceEquals(_filterIndexCancellation, source))
            {
                _filterIndexCancellation = null;
                source.Dispose();
            }
        }
    }

    private async Task<IReadOnlyList<string>> ReadFilterPathsAsync(string treeOid, CancellationToken cancellationToken)
    {
        var paths = new List<string>();
        await foreach (var path in _listAllPaths(treeOid, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (path.Length > 0)
            {
                paths.Add(path);
            }
        }

        paths.Sort(FilterPathComparison);
        return paths;
    }

    private void ScheduleFilterApply()
    {
        if (_disposed || _filterText.Length == 0 || _filterIndexState != FilterIndexState.Ready || _filterPaths is null)
        {
            return;
        }

        if (_filterUi is null)
        {
            StartFilterApply();
            return;
        }

        _filterTimer ??= _filterUi.CreateTimer(FilterDebounceDelay, OnFilterTimerTick);
        _filterTimer.Interval = FilterDebounceDelay;
        _filterTimer.Stop();
        _filterTimer.Start();
    }

    private void OnFilterTimerTick()
    {
        _filterTimer?.Stop();
        if (_disposed || _filterText.Length == 0 || _filterIndexState != FilterIndexState.Ready || _filterPaths is null)
        {
            return;
        }

        StartFilterApply();
    }

    private void StartFilterApply()
    {
        CancelFilterApply();
        if (_filterPaths is not { } paths)
        {
            return;
        }

        var query = _filterText;
        var version = _filterVersion;
        var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _filterApplyCancellation = source;
        _observeChild(ApplyFilterAsync(version, query, paths, source));
    }

    private async Task ApplyFilterAsync(
        int version,
        string query,
        IReadOnlyList<string> paths,
        CancellationTokenSource source)
    {
        var token = source.Token;
        try
        {
            var result = await Task.Run(() => RepoFileFilter.Match(paths, query, token), token);
            token.ThrowIfCancellationRequested();
            await RunOnFilterUiAsync(() =>
            {
                if (_disposed || version != _filterVersion || token.IsCancellationRequested
                    || _filterText != query || !ReferenceEquals(_filterPaths, paths)
                    || _filterIndexState != FilterIndexState.Ready)
                {
                    return;
                }

                var selectedPath = _filterSelectedMatch?.Path;
                var matches = result.Matches;
                RepoFileMatch? selected = null;
                if (selectedPath is not null)
                {
                    foreach (var match in matches)
                    {
                        if (string.Equals(match.Path, selectedPath, StringComparison.Ordinal))
                        {
                            selected = match;
                            break;
                        }
                    }
                }

                _filterResults = matches;
                _filterSelectedMatch = selected;
                _filterTotal = result.TotalMatches;
                _filterTruncated = result.Truncated;
                _filterResultsReady = true;
                NotifyFilterViewChanged(listChanged: true);
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(_filterApplyCancellation, source))
            {
                _filterApplyCancellation = null;
                source.Dispose();
            }
        }
    }

    private void ResetFilterForCommitChange()
    {
        CancelFilterReveal();
        ++_filterIndexScope;
        ++_filterVersion;
        CancelFilterIndex();
        CancelFilterApply();
        StopFilterTimer();
        _filterTreeOid = string.Empty;
        _filterPaths = null;
        _filterIndexState = FilterIndexState.Idle;
        _filterIndexError = string.Empty;
        _filterResults = [];
        _filterSelectedMatch = null;
        _filterResultsReady = false;
        _filterTruncated = false;
        _filterTotal = 0;
    }

    private void ClearFilterTextOnUnavailable()
    {
        _filterText = string.Empty;
    }

    private void ResumeFilterAfterPublication()
    {
        if (_disposed || _filterText.Length == 0 || !_isAvailable || _commitSha.Length == 0)
        {
            return;
        }

        StartFilterIndexLoad();
        NotifyFilterViewChanged(listChanged: false);
    }

    private void NotifyFilterViewChanged(bool listChanged)
    {
        if (_disposed)
        {
            return;
        }

        OnPropertyChanged(nameof(IsFilterActive));
        OnPropertyChanged(nameof(IsFilterLoading));
        OnPropertyChanged(nameof(FilterLoadingText));
        OnPropertyChanged(nameof(HasFilterError));
        OnPropertyChanged(nameof(FilterErrorText));
        OnPropertyChanged(nameof(CanRetryFilter));
        OnPropertyChanged(nameof(HasNoFilterMatches));
        OnPropertyChanged(nameof(FilterNoMatchText));
        OnPropertyChanged(nameof(HasFilterMoreMatches));
        OnPropertyChanged(nameof(FilterMoreText));
        if (listChanged)
        {
            _publishingFilterSelection = true;
            try
            {
                OnPropertyChanged(nameof(FilterResults));
                OnPropertyChanged(nameof(HasFilterResults));
                OnPropertyChanged(nameof(FilterSelectedMatch));
            }
            finally
            {
                _publishingFilterSelection = false;
            }
        }
    }

    private Task RunOnFilterUiAsync(Action action)
    {
        if (_disposed)
        {
            return Task.CompletedTask;
        }

        if (_filterUi is { } ui && !ui.CheckAccess())
        {
            return ui.InvokeAsync(action);
        }

        action();
        return Task.CompletedTask;
    }

    private void CancelFilterIndex() => CancellationSources.CancelAndDispose(ref _filterIndexCancellation);

    private void CancelFilterApply() => CancellationSources.CancelAndDispose(ref _filterApplyCancellation);

    private void CancelFilterReveal() => CancellationSources.CancelAndDispose(ref _filterRevealCancellation);

    private void StopFilterTimer() => _filterTimer?.Stop();

    private void ReleaseFilter()
    {
        CancelFilterReveal();
        ++_filterIndexScope;
        ++_filterVersion;
        CancelFilterIndex();
        CancelFilterApply();
        StopFilterTimer();
        _filterTimer = null;
        _filterTreeOid = string.Empty;
        _filterPaths = null;
        _filterIndexState = FilterIndexState.Idle;
        _filterIndexError = string.Empty;
        _filterText = string.Empty;
        _filterResults = [];
        _filterSelectedMatch = null;
        _filterResultsReady = false;
        _filterTruncated = false;
        _filterTotal = 0;
    }

    private enum FilterIndexState
    {
        Idle,
        Resolving,
        Loading,
        Ready,
        Failed,
    }
}
