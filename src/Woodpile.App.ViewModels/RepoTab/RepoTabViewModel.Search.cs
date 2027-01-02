using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Running;
using Woodpile.Git.Search;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _isSearchActive;

    [ObservableProperty]
    private bool _isFileSearch;

    public event Action<string?>? SearchStatusChanged;

    private List<int> _searchMatches = [];
    private HashSet<int> _searchMatchSet = [];
    private bool _searchIncomplete;
    private bool _searchStopped;
    private string? _searchUnavailableMessage;
    private bool _searchSourcePublished;
    private bool _searchResultsReady;
    private int _activeSearchSourceGeneration;

    // Test seam (InternalsVisibleTo): true when a file search reads the complete file list.
    internal bool IsPathIndexCompleteForTests => _pathIndex?.IsComplete == true;

    // Test seam (InternalsVisibleTo): true when search results wait for a pending filter scan.
    internal bool HasPendingSearchResultsForTests => _searchResultsReady && !_searchSourcePublished;

    partial void OnSearchTextChanged(string value) => ScheduleSearch(value);

    public void ScheduleSearch(string? rawQuery)
    {
        if (_disposed)
        {
            return;
        }

        CancelAndDispose(ref _searchCancellation);
        var query = rawQuery ?? string.Empty;
        var generation = ++_searchGeneration;
        if (string.IsNullOrWhiteSpace(query))
        {
            ClearSearch();
            return;
        }

        var cancellation = new CancellationTokenSource();
        _searchCancellation = cancellation;
        var token = cancellation.Token;
        _ui.Observe(
            Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(150, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                await _ui.InvokeAsync(
                    () => _ui.Observe(RunSearchAsync(query, generation, token), "Search"));
            }),
            "Search delay");
    }

    private void ClearSearch()
    {
        if (!_ui.CheckAccess())
        {
            _ui.Post(ClearSearch);
            return;
        }

        var wasActive = IsSearchActive;
        _activeSearchSource = null;
        IsSearchActive = false;
        IsFileSearch = false;
        _searchIncomplete = false;
        _searchStopped = false;
        _searchUnavailableMessage = null;
        _searchSourcePublished = false;
        _searchResultsReady = false;
        _activeSearchSourceGeneration = 0;
        _searchMatches = [];
        _searchMatchSet = [];
        if (HasActiveFilter)
        {
            var source = _historySource;
            if (!_filterAwaitingApply && source is not null && ReferenceEquals(_filterMatchSource, source))
            {
                var filterSource = BuildFilterSource(source, _filterMatches);
                _filterSource = filterSource;
                var selectedSha = CommitDetails.SelectedCommit?.Sha;
                var place = FirstVisibleRow?.Invoke();
                ShowResultSource(filterSource, selectedSha, place);
                UpdateFilterCountSummary();
            }
            else if (!_filterAwaitingApply && source is not null)
            {
                ScheduleFilterApply();
            }

            _selectedInSearch = null;
            OnPropertyChanged(nameof(HistoryEmptyMessage));
            SearchStatusChanged?.Invoke(null);
            return;
        }

        if (wasActive && _historySource is not null)
        {
            ShowHistoryAfterSearch(_historySource);
        }
        else
        {
            HistoryItems = _historySource;
        }

        if (_historySource is not null)
        {
            SetFullHistorySummary();
        }

        ForgetPlaceBeforeSearch();
        OnPropertyChanged(nameof(HistoryEmptyMessage));
        SearchStatusChanged?.Invoke(null);
    }

    private void ShowHistoryAfterSearch(HistoryItemsSource source)
    {
        var (sha, isReveal) = SearchReturn.Resolve(
            CommitDetails.SelectedCommit?.Sha ?? _selectedInSearch,
            _selectedBeforeSearch,
            source.IndexOfSha);
        HistoryRowsReplacing?.Invoke();
        try
        {
            CommitDetails.ResetCommitComparison();
            HistoryItems = source;
            if (sha is not null && source[source.IndexOfSha(sha)] is HistoryRow row)
            {
                CommitDetails.SelectReloadedCommit(row);
            }
            else
            {
                CommitDetails.SelectedCommit = null;
            }
        }
        finally
        {
            HistoryRowsReplaced?.Invoke(isReveal, _placeBeforeSearch);
        }
    }

    private void ForgetPlaceBeforeSearch()
    {
        _selectedBeforeSearch = null;
        _selectedInSearch = null;
        _placeBeforeSearch = null;
    }

    private async Task RunSearchAsync(string rawQuery, int generation, CancellationToken token)
    {
        var source = _historySource;
        if (source is null)
        {
            return;
        }

        var query = SearchQuery.Parse(rawQuery);
        if (query.IsEmpty)
        {
            ClearSearch();
            return;
        }

        try
        {
            var wasResultView = IsResultViewActive;
            if (IsSearchActive)
            {
                // The choice in the old results still counts when the new ones arrive.
                _selectedInSearch = CommitDetails.SelectedCommit?.Sha ?? _selectedInSearch;
            }
            else if (!wasResultView)
            {
                _selectedBeforeSearch = CommitDetails.SelectedCommit?.Sha;
                _placeBeforeSearch = FirstVisibleRow?.Invoke();
                _selectedInSearch = null;
            }
            else
            {
                _selectedInSearch = CommitDetails.SelectedCommit?.Sha;
            }

            IsSearchActive = true;
            IsFileSearch = query.Field == SearchField.File;
            _searchIncomplete = false;
            _searchStopped = false;
            _searchUnavailableMessage = null;
            _searchSourcePublished = false;
            _searchResultsReady = false;
            if (query.Field == SearchField.File)
            {
                var fileResultSource = new SearchResultsSource(source);
                _activeSearchSource = fileResultSource;
                _activeSearchSourceGeneration = generation;
                _searchMatches = [];
                _searchMatchSet = [];
                await SearchFilesByPathIndexAsync(query, fileResultSource, source.Index, generation, token).ConfigureAwait(false);
                return;
            }

            var matches = await Task.Run(() => source.Index.SearchMetadata(query, token), token).ConfigureAwait(false);
            if (token.IsCancellationRequested || generation != _searchGeneration)
            {
                return;
            }

            SearchResultsSource? resultSource = null;
            await _ui.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested || generation != _searchGeneration
                    || !ReferenceEquals(_historySource, source) || !IsSearchActive)
                {
                    return;
                }

                resultSource = new SearchResultsSource(source);
                _activeSearchSource = resultSource;
                _activeSearchSourceGeneration = generation;
                _searchMatches = [];
                _searchMatchSet = [];
                AddSearchPositions(resultSource, matches);
                _searchResultsReady = true;
                if (_filterAwaitingApply)
                {
                    return;
                }

                var selectedSha = wasResultView ? CommitDetails.SelectedCommit?.Sha : null;
                var place = wasResultView ? FirstVisibleRow?.Invoke() : null;
                ShowResultSource(resultSource, selectedSha, place);
                _searchSourcePublished = true;
                UpdateSearchSummary();
            });

            if (resultSource is null || token.IsCancellationRequested || generation != _searchGeneration)
            {
                return;
            }

            if (query.Field == SearchField.All && !string.IsNullOrWhiteSpace(query.Text))
            {
                await SearchBodiesAsync(query, resultSource, source.Index, generation, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (generation == _searchGeneration)
            {
                await _ui.InvokeAsync(() =>
                {
                    if (generation == _searchGeneration)
                    {
                        SearchStatusChanged?.Invoke(null);
                    }
                });
            }
        }
    }

    private void AddSearchPositions(SearchResultsSource resultSource, IReadOnlyList<int> positions)
    {
        var filterLookup = _filterMatchLookup;
        var filterPending = _filterAwaitingApply;
        foreach (var position in positions)
        {
            if (!_searchMatchSet.Add(position))
            {
                continue;
            }

            _searchMatches.Add(position);
            var canShow = !HasActiveFilter
                || (!filterPending && filterLookup is not null && filterLookup.Contains(position));
            if (canShow)
            {
                resultSource.AddIndex(position);
            }
        }
    }

    private bool TryPublishSearchResultSource(SearchResultsSource resultSource)
    {
        if (_searchSourcePublished || _filterAwaitingApply || !IsSearchActive
            || _activeSearchSourceGeneration != _searchGeneration
            || !ReferenceEquals(_activeSearchSource, resultSource)
            || _historySource is null || !ReferenceEquals(resultSource.Index, _historySource.Index))
        {
            return false;
        }

        // Results from a file list that is still built can miss the selected commit. The complete ones bring it back.
        var shownSha = CommitDetails.SelectedCommit?.Sha;
        var selectedSha = shownSha ?? _selectedInSearch ?? _selectedBeforeSearch;
        var place = FirstVisibleRow?.Invoke();
        resultSource.ReplaceIndices(FilteredSearchIndices());
        ShowResultSource(resultSource, selectedSha, place, revealSelected: shownSha is null);
        _searchSourcePublished = true;
        UpdateSearchSummary();
        return true;
    }

    private void UpdateSearchSummary()
    {
        if (!IsSearchActive || !_searchSourcePublished)
        {
            return;
        }

        if (_searchUnavailableMessage is not null)
        {
            HistorySummary = _searchUnavailableMessage;
            return;
        }

        var count = _activeSearchSource?.Count ?? 0;
        HistorySummary = _searchIncomplete
            ? $"Found {count} (incomplete)"
            : CommitSearch.Summary(count, _searchStopped);
    }

    private async Task SearchBodiesAsync(
        SearchQuery query,
        SearchResultsSource resultSource,
        HistoryIndex index,
        int generation,
        CancellationToken token)
    {
        try
        {
            await _ui.InvokeAsync(() =>
            {
                if (generation == _searchGeneration)
                {
                    SearchStatusChanged?.Invoke("Searching descriptions...");
                }
            });

            List<string> arguments =
            [
                "log",
                "--no-show-signature",
                "--encoding=UTF-8",
                .. AllRefsArguments,
                "-i",
                "--fixed-strings",
                $"--grep={query.Text}",
                "--format=%H",
            ];
            await ShowGitMatchesAsync(
                Session.Runner.StreamAsync(RepoPath, arguments, '\n', new GitOptions { BackgroundRead = true }, token),
                resultSource,
                index,
                generation,
                token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task ShowGitMatchesAsync(
        IAsyncEnumerable<string> lines,
        SearchResultsSource resultSource,
        HistoryIndex index,
        int generation,
        CancellationToken token)
    {
        var completed = await CommitSearch.ReadAsync(lines, index.TryGetIndex, positions => ShowAsync(positions, stopped: false))
            .ConfigureAwait(false);
        await ShowAsync([], stopped: !completed).ConfigureAwait(false);

        async Task ShowAsync(IReadOnlyList<int> positions, bool stopped) =>
            await _ui.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested || generation != _searchGeneration || !ReferenceEquals(_activeSearchSource, resultSource))
                {
                    return;
                }

                AddSearchPositions(resultSource, positions);
                _searchStopped = stopped;
                _searchResultsReady = true;
                if (!TryPublishSearchResultSource(resultSource) && _searchSourcePublished)
                {
                    UpdateSearchSummary();
                }
            });
    }

    private void StartPathIndexBuild()
    {
        if (_disposed || _pathIndexDisposed || _pathIndexCancellation?.IsCancellationRequested == true)
        {
            return;
        }

        _pathIndexBuildRequested = true;
        if (_pathIndexTask is { IsCompleted: false })
        {
            return;
        }

        _pathIndexCancellation ??= new CancellationTokenSource();
        var token = _pathIndexCancellation.Token;
        _pathIndexTask = Task.Run(() => RunPathIndexBuildLoopAsync(token));
    }

    private async Task RunPathIndexBuildLoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await _ui.InvokeAsync(() => _pathIndexBuildRequested = false);
                if (token.IsCancellationRequested)
                {
                    return;
                }

                await BuildPathIndexAsync(token).ConfigureAwait(false);
                if (token.IsCancellationRequested)
                {
                    return;
                }

                var repeat = await _ui.InvokeAsync(() => _pathIndexBuildRequested);
                if (!repeat)
                {
                    return;
                }
            }
        }
        finally
        {
            await _ui.InvokeAsync(() =>
            {
                _pathIndexTask = null;
                if (!_pathIndexDisposed && !token.IsCancellationRequested && _pathIndexBuildRequested)
                {
                    StartPathIndexBuild();
                }
            });
        }
    }

    private async Task BuildPathIndexAsync(CancellationToken token)
    {
        var cachePath = PathIndexCache.GetCachePath(_cacheDirectory, Session.CommonDir);
        try
        {
            await _ui.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested)
                {
                    SearchStatusChanged?.Invoke("Loading the file list...");
                }
            });

            var index = _pathIndexCoordinator.GetOrLoad(Session.CommonDir, cachePath, token);
            _pathIndex = index;
            await _ui.InvokeAsync(() =>
            {
                _pathIndexReady.TrySetResult(index);
                if (!token.IsCancellationRequested
                    && SearchQuery.Parse(SearchText).Field == SearchField.File
                    && !string.IsNullOrWhiteSpace(SearchText))
                {
                    ScheduleSearch(SearchText);
                }
            });

            if (token.IsCancellationRequested)
            {
                return;
            }

            await _pathIndexCoordinator.BuildAsync(
                Session.CommonDir,
                Session.Runner,
                RepoPath,
                cachePath,
                (processed, total) =>
                {
                    var percent = total > 0 ? Math.Min(100, (int)(processed * 100L / total)) : 100;
                    _ui.Post(() =>
                    {
                        if (!token.IsCancellationRequested)
                        {
                            SearchStatusChanged?.Invoke($"Building the file list: {percent}%");
                        }
                    });
                },
                token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException)
        {
            await _ui.InvokeAsync(() =>
            {
                _pathIndexReady.TrySetResult(_pathIndex);
                SearchStatusChanged?.Invoke(null);
            });
        }
        finally
        {
            await _ui.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                SearchStatusChanged?.Invoke(null);
                if (SearchQuery.Parse(SearchText).Field == SearchField.File
                    && !string.IsNullOrWhiteSpace(SearchText))
                {
                    ScheduleSearch(SearchText);
                }
            });
        }
    }

    private async Task SearchFilesByPathIndexAsync(
        SearchQuery query,
        SearchResultsSource resultSource,
        HistoryIndex historyIndex,
        int generation,
        CancellationToken token)
    {
        try
        {
            var index = _pathIndex ?? await _pathIndexReady.Task.WaitAsync(token).ConfigureAwait(false);
            if (index is null)
            {
                await _ui.InvokeAsync(() =>
                {
                    if (generation == _searchGeneration && ReferenceEquals(_activeSearchSource, resultSource))
                    {
                        _searchUnavailableMessage = "The file list is not available. Use Search via git.";
                        _searchResultsReady = true;
                        TryPublishSearchResultSource(resultSource);
                    }
                });
                return;
            }

            var shas = await Task.Run(() => index.Search(query.Text, token), token).ConfigureAwait(false);
            var matches = new List<int>(shas.Count);
            foreach (var sha in shas)
            {
                var position = historyIndex.TryGetIndex(sha);
                if (position >= 0)
                {
                    matches.Add(position);
                }
            }

            var complete = index.IsComplete;
            await _ui.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested || generation != _searchGeneration || !ReferenceEquals(_activeSearchSource, resultSource))
                {
                    return;
                }

                AddSearchPositions(resultSource, matches);
                _searchIncomplete = !complete;
                _searchResultsReady = true;
                if (!TryPublishSearchResultSource(resultSource) && _searchSourcePublished)
                {
                    UpdateSearchSummary();
                }
            });
        }
        catch (OperationCanceledException)
        {
        }
    }

    public async Task SearchFilesViaGitAsync()
    {
        if (!_ui.CheckAccess())
        {
            await _ui.InvokeAsync(SearchFilesViaGitAsync);
            return;
        }

        var source = _historySource;
        var resultSource = _activeSearchSource;
        var query = SearchQuery.Parse(SearchText);
        if (source is null || resultSource is null || query.Field != SearchField.File || query.IsEmpty)
        {
            return;
        }

        var generation = _searchGeneration;
        var token = _searchCancellation?.Token ?? CancellationToken.None;
        try
        {
            _searchIncomplete = false;
            _searchStopped = false;
            _searchUnavailableMessage = null;
            SearchStatusChanged?.Invoke("Searching files via git...");
            List<string> arguments =
            [
                "log",
                "--no-show-signature",
                "--encoding=UTF-8",
                .. AllRefsArguments,
                "--format=%H",
                "--",
                $"*{query.Text}*",
            ];
            await ShowGitMatchesAsync(
                Session.Runner.StreamAsync(
                    RepoPath,
                    arguments,
                    '\n',
                    new GitOptions
                    {
                        BackgroundRead = true,
                        AdditionalEnvironment = new Dictionary<string, string> { ["GIT_LITERAL_PATHSPECS"] = "0" },
                    },
                    token),
                resultSource,
                resultSource.Index,
                generation,
                token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            await _ui.InvokeAsync(() =>
            {
                if (generation == _searchGeneration)
                {
                    SearchStatusChanged?.Invoke(null);
                }
            });
        }
    }
}
