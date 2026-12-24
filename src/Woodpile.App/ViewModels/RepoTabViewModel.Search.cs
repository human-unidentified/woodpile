using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Running;
using Woodpile.Git.Search;
using Woodpile.Platform.Storage;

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
        App.FireAndForget(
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

                await Dispatcher.UIThread.InvokeAsync(
                    () => App.FireAndForget(RunSearchAsync(query, generation, token), "Search"));
            }),
            "Search delay");
    }

    private void ClearSearch()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(ClearSearch);
            return;
        }

        var wasActive = IsSearchActive;
        _activeSearchSource = null;
        IsSearchActive = false;
        IsFileSearch = false;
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
            HistorySummary = _historySource.Count == 1 ? "1 commit" : $"{_historySource.Count:N0} commits";
        }

        ForgetPlaceBeforeSearch();
        SearchStatusChanged?.Invoke(null);
    }

    private void ShowHistoryAfterSearch(HistoryItemsSource source)
    {
        var (sha, isReveal) = SearchReturn.Resolve(
            SelectedCommit?.Sha ?? _selectedInSearch,
            _selectedBeforeSearch,
            source.IndexOfSha);
        HistoryRowsReplacing?.Invoke();
        try
        {
            ResetCommitComparison();
            HistoryItems = source;
            if (sha is not null && source[source.IndexOfSha(sha)] is HistoryRow row)
            {
                SelectReloadedCommit(row);
            }
            else
            {
                SelectedCommit = null;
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
            if (IsSearchActive)
            {
                // The new results have no selection. The choice in the old ones still counts.
                _selectedInSearch = SelectedCommit?.Sha ?? _selectedInSearch;
            }
            else
            {
                _selectedBeforeSearch = SelectedCommit?.Sha;
                _placeBeforeSearch = FirstVisibleRow?.Invoke();
            }

            IsSearchActive = true;
            var resultSource = new SearchResultsSource(source);
            _activeSearchSource = resultSource;
            HistoryItems = resultSource;
            ResetCommitComparison();
            SelectedCommit = null;
            HistorySummary = "Found 0";
            IsFileSearch = query.Field == SearchField.File;
            if (query.Field == SearchField.File)
            {
                await SearchFilesByPathIndexAsync(query, resultSource, source.Index, generation, token).ConfigureAwait(false);
                return;
            }

            var matches = await Task.Run(() => source.Index.SearchMetadata(query, token), token).ConfigureAwait(false);
            if (token.IsCancellationRequested || generation != _searchGeneration)
            {
                return;
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested || generation != _searchGeneration || !ReferenceEquals(_activeSearchSource, resultSource))
                {
                    return;
                }

                foreach (var index in matches)
                {
                    resultSource.AddIndex(index);
                }

                HistorySummary = $"Found {resultSource.Count}";
            });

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
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (generation == _searchGeneration)
                    {
                        SearchStatusChanged?.Invoke(null);
                    }
                });
            }
        }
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
            await Dispatcher.UIThread.InvokeAsync(() =>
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
        if (!completed)
        {
            await ShowAsync([], stopped: true).ConfigureAwait(false);
        }

        async Task ShowAsync(IReadOnlyList<int> positions, bool stopped) =>
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested || generation != _searchGeneration || !ReferenceEquals(_activeSearchSource, resultSource))
                {
                    return;
                }

                foreach (var position in positions)
                {
                    resultSource.AddIndex(position);
                }

                HistorySummary = CommitSearch.Summary(resultSource.Count, stopped);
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
                await Dispatcher.UIThread.InvokeAsync(() => _pathIndexBuildRequested = false);
                if (token.IsCancellationRequested)
                {
                    return;
                }

                await BuildPathIndexAsync(token).ConfigureAwait(false);
                if (token.IsCancellationRequested)
                {
                    return;
                }

                var repeat = await Dispatcher.UIThread.InvokeAsync(() => _pathIndexBuildRequested);
                if (!repeat)
                {
                    return;
                }
            }
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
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
        var cachePath = PathIndexCache.GetCachePath(AppPaths.ForCurrentProcess().CacheDirectory, Session.CommonDir);
        try
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested)
                {
                    SearchStatusChanged?.Invoke("Loading the file list...");
                }
            });

            var index = _pathIndexCoordinator.GetOrLoad(Session.CommonDir, cachePath, token);
            _pathIndex = index;
            await Dispatcher.UIThread.InvokeAsync(() =>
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
                    Dispatcher.UIThread.Post(() =>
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
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _pathIndexReady.TrySetResult(_pathIndex);
                SearchStatusChanged?.Invoke(null);
            });
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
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
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (generation == _searchGeneration && ReferenceEquals(_activeSearchSource, resultSource))
                    {
                        HistorySummary = "The file list is not available. Use Search via git.";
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
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested || generation != _searchGeneration || !ReferenceEquals(_activeSearchSource, resultSource))
                {
                    return;
                }

                foreach (var position in matches)
                {
                    resultSource.AddIndex(position);
                }

                HistorySummary = complete
                    ? $"Found {resultSource.Count}"
                    : $"Found {resultSource.Count} (incomplete)";
            });
        }
        catch (OperationCanceledException)
        {
        }
    }

    public async Task SearchFilesViaGitAsync()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            await Dispatcher.UIThread.InvokeAsync(SearchFilesViaGitAsync);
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
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (generation == _searchGeneration)
                {
                    SearchStatusChanged?.Invoke(null);
                }
            });
        }
    }
}
