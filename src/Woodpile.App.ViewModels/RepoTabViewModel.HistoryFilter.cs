using System.Collections;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Search;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    private readonly HashSet<string> _selectedFilterAuthors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HistoryFilterAuthor> _filterAuthorLookup = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _filterCancellation;
    private int _filterGeneration;
    private List<int> _filterMatches = [];
    private HashSet<int>? _filterMatchLookup;
    private HistoryItemsSource? _filterMatchSource;
    private bool _filterAwaitingApply;
    private Task? _filterApplyTask;
    private SearchResultsSource? _filterSource;
    private bool _updatingFilterFields;
    private DateOnly? _filterFrom;
    private DateOnly? _filterTo;

    [ObservableProperty]
    private string _filterAuthorSearchText = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<string> _filteredAuthors = [];

    [ObservableProperty]
    private IReadOnlyList<HistoryFilterAuthor> _filterAuthorItems = [];

    [ObservableProperty]
    private int _filterDatePresetIndex = HistoryFilterPresets.AnyTimeIndex;

    [ObservableProperty]
    private DateTime? _filterFromDate;

    [ObservableProperty]
    private DateTime? _filterToDate;

    public IReadOnlyList<string> DatePresetLabels => HistoryFilterPresets.Labels;

    public bool HasFilteredAuthors => FilteredAuthors.Count > 0;

    public bool HasNoMatchingFilterAuthors => FilteredAuthors.Count > 0 && FilterAuthorItems.Count == 0;

    public bool HasActiveFilter => _selectedFilterAuthors.Count > 0 || _filterFrom is not null || _filterTo is not null;

    public bool IsFilterDateRangeInvalid => _filterFrom is { } from && _filterTo is { } to && from > to;

    public string FilterSummary
    {
        get
        {
            if (!HasActiveFilter)
            {
                return string.Empty;
            }

            var authors = SelectedFilterAuthorNames();
            var authorText = authors.Count switch
            {
                0 => string.Empty,
                1 => authors[0],
                2 => $"{authors[0]}, {authors[1]}",
                _ => $"{authors[0]}, {authors[1]} +{authors.Count - 2}",
            };
            var dateText = FilterDateSummary();
            var parts = new List<string>(2);
            if (authorText.Length > 0)
            {
                parts.Add(authorText);
            }

            if (dateText.Length > 0)
            {
                parts.Add(dateText);
            }

            return $"Filter: {string.Join(" · ", parts)}";
        }
    }

    public int ActiveFilterCount => _selectedFilterAuthors.Count + (HasFilterDateRange ? 1 : 0);

    public string FilterButtonText => HasActiveFilter ? $"Filter ({ActiveFilterCount})" : "Filter";

    public string FilterButtonAccessibleName => HasActiveFilter
        ? $"History filter, {FilterSummary}"
        : "History filter";

    public string FilterButtonToolTip => HasActiveFilter
        ? $"{FilterSummary}. Click to change the filter."
        : "Filter commits by author and author date.";

    public string HistoryEmptyMessage =>
        IsSearchActive && HasActiveFilter
            ? "No commits match the search and filter. Try another query or clear the filter."
            : IsSearchActive
                ? "Nothing found. Try All branches or another query."
                : HasActiveFilter
                    ? "No commits match the filter. Clear the filter or choose other authors or dates."
                    : "Nothing found. Try All branches or another query.";

    private bool HasFilterDateRange => _filterFrom is not null || _filterTo is not null;

    partial void OnIsSearchActiveChanged(bool value)
    {
        OnPropertyChanged(nameof(HistoryEmptyMessage));
        OnPropertyChanged(nameof(FilterButtonToolTip));
    }

    partial void OnFilterAuthorSearchTextChanged(string value) => RebuildFilterAuthorItems();

    partial void OnFilteredAuthorsChanged(IReadOnlyList<string> value)
    {
        OnPropertyChanged(nameof(HasFilteredAuthors));
        OnPropertyChanged(nameof(HasNoMatchingFilterAuthors));
    }

    partial void OnFilterAuthorItemsChanged(IReadOnlyList<HistoryFilterAuthor> value)
    {
        OnPropertyChanged(nameof(HasNoMatchingFilterAuthors));
    }

    partial void OnFilterDatePresetIndexChanged(int value)
    {
        if (_updatingFilterFields)
        {
            return;
        }

        var preset = HistoryFilterPresets.FromIndex(value);
        if (preset == HistoryDatePreset.Custom)
        {
            NotifyFilterChanged();
            return;
        }

        var wasResultView = IsResultViewActive;
        var (from, to) = HistoryFilterPresets.Range(preset, DateOnly.FromDateTime(DateTime.Today));
        _filterFrom = from;
        _filterTo = to;
        SetFilterDateFields(from, to, value);
        AfterFilterCriteriaChanged(wasResultView);
    }

    partial void OnFilterFromDateChanged(DateTime? value)
    {
        if (_updatingFilterFields)
        {
            return;
        }

        var date = value is { } dateTime ? DateOnly.FromDateTime(dateTime.Date) : (DateOnly?)null;
        if (_filterFrom == date)
        {
            return;
        }

        var wasResultView = IsResultViewActive;
        _filterFrom = date;
        if (FilterDatePresetIndex != HistoryFilterPresets.CustomIndex)
        {
            _updatingFilterFields = true;
            try
            {
                FilterDatePresetIndex = HistoryFilterPresets.CustomIndex;
            }
            finally
            {
                _updatingFilterFields = false;
            }
        }

        AfterFilterCriteriaChanged(wasResultView);
    }

    partial void OnFilterToDateChanged(DateTime? value)
    {
        if (_updatingFilterFields)
        {
            return;
        }

        var date = value is { } dateTime ? DateOnly.FromDateTime(dateTime.Date) : (DateOnly?)null;
        if (_filterTo == date)
        {
            return;
        }

        var wasResultView = IsResultViewActive;
        _filterTo = date;
        if (FilterDatePresetIndex != HistoryFilterPresets.CustomIndex)
        {
            _updatingFilterFields = true;
            try
            {
                FilterDatePresetIndex = HistoryFilterPresets.CustomIndex;
            }
            finally
            {
                _updatingFilterFields = false;
            }
        }

        AfterFilterCriteriaChanged(wasResultView);
    }

    // Test seam (InternalsVisibleTo): pauses after a filter scan so tests can change or clear the filter in flight.
    internal Func<HistoryFilter, CancellationToken, Task>? FilterScanGateForTests { get; set; }

    internal Task FilterScanTaskForTests => _filterApplyTask ?? Task.CompletedTask;

    public void ClearHistoryFilter()
    {
        if (!_ui.CheckAccess())
        {
            _ui.Post(ClearHistoryFilter);
            return;
        }

        ClearHistoryFilterCore();
    }

    public Task ClearHistoryFilterAsync()
    {
        if (_ui.CheckAccess())
        {
            ClearHistoryFilterCore();
            return Task.CompletedTask;
        }

        return _ui.InvokeAsync(ClearHistoryFilterAsync);
    }

    private void ClearHistoryFilterCore()
    {
        if (!HasActiveFilter && string.IsNullOrEmpty(FilterAuthorSearchText))
        {
            return;
        }

        CancelAndDispose(ref _filterCancellation);
        _filterGeneration++;
        _filterAwaitingApply = false;
        _selectedFilterAuthors.Clear();
        foreach (var item in _filterAuthorLookup.Values)
        {
            item.SetSelectedSilently(false);
        }

        _filterFrom = null;
        _filterTo = null;
        _updatingFilterFields = true;
        try
        {
            FilterDatePresetIndex = HistoryFilterPresets.AnyTimeIndex;
            FilterFromDate = null;
            FilterToDate = null;
        }
        finally
        {
            _updatingFilterFields = false;
        }

        if (!string.IsNullOrEmpty(FilterAuthorSearchText))
        {
            FilterAuthorSearchText = string.Empty;
        }

        NotifyFilterChanged();
        ApplyFilterCleared();
    }

    private void NotifyFilterChanged()
    {
        OnPropertyChanged(nameof(HasActiveFilter));
        OnPropertyChanged(nameof(ActiveFilterCount));
        OnPropertyChanged(nameof(FilterSummary));
        OnPropertyChanged(nameof(FilterButtonText));
        OnPropertyChanged(nameof(FilterButtonAccessibleName));
        OnPropertyChanged(nameof(FilterButtonToolTip));
        OnPropertyChanged(nameof(IsFilterDateRangeInvalid));
        OnPropertyChanged(nameof(HistoryEmptyMessage));
    }

    private void SetFilterDateFields(DateOnly? from, DateOnly? to, int? presetIndex)
    {
        _updatingFilterFields = true;
        try
        {
            FilterFromDate = from is { } fromDate ? fromDate.ToDateTime(TimeOnly.MinValue) : null;
            FilterToDate = to is { } toDate ? toDate.ToDateTime(TimeOnly.MinValue) : null;
            if (presetIndex is { } index)
            {
                FilterDatePresetIndex = index;
            }
        }
        finally
        {
            _updatingFilterFields = false;
        }
    }

    private void AfterFilterCriteriaChanged(bool wasResultView)
    {
        NotifyFilterChanged();
        if (!wasResultView && IsResultViewActive)
        {
            _selectedBeforeSearch = CommitDetails.SelectedCommit?.Sha;
            _placeBeforeSearch = FirstVisibleRow?.Invoke();
            _selectedInSearch = null;
        }

        ScheduleFilterApply();
    }

    private void OnFilterAuthorSelectionChanged(HistoryFilterAuthor author, bool selected)
    {
        var wasResultView = IsResultViewActive;
        if (selected)
        {
            _selectedFilterAuthors.Add(author.Name);
        }
        else
        {
            _selectedFilterAuthors.Remove(author.Name);
        }

        AfterFilterCriteriaChanged(wasResultView);
    }

    private HistoryFilter BuildHistoryFilter()
    {
        if (!HasActiveFilter)
        {
            return HistoryFilter.Empty;
        }

        return new HistoryFilter(SelectedFilterAuthorNames(), _filterFrom, _filterTo);
    }

    private IReadOnlyList<string> SelectedFilterAuthorNames() =>
        _selectedFilterAuthors
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(name => name, StringComparer.Ordinal)
            .ToArray();

    private string FilterDateSummary()
    {
        var preset = HistoryFilterPresets.FromIndex(FilterDatePresetIndex);
        if (preset is HistoryDatePreset.Last7Days or HistoryDatePreset.Last30Days or HistoryDatePreset.ThisYear)
        {
            return HistoryFilterPresets.Labels[FilterDatePresetIndex];
        }

        if (_filterFrom is { } from && _filterTo is { } to)
        {
            return $"{from:yyyy-MM-dd} to {to:yyyy-MM-dd}";
        }

        if (_filterFrom is { } fromOnly)
        {
            return $"from {fromOnly:yyyy-MM-dd}";
        }

        if (_filterTo is { } toOnly)
        {
            return $"to {toOnly:yyyy-MM-dd}";
        }

        return string.Empty;
    }

    private void RefreshFilterAuthors()
    {
        var source = _historySource;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (source is not null)
        {
            foreach (var author in source.Index.GetAuthors())
            {
                if (!string.IsNullOrWhiteSpace(author))
                {
                    names.Add(author);
                }
            }
        }

        var sorted = names
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(name => name, StringComparer.Ordinal)
            .ToArray();
        foreach (var name in _filterAuthorLookup.Keys.Where(name => !names.Contains(name)).ToArray())
        {
            _filterAuthorLookup[name].SelectionChanged -= OnFilterAuthorSelectionChanged;
            _filterAuthorLookup.Remove(name);
        }

        FilteredAuthors = sorted;
        RebuildFilterAuthorItems();
    }

    private void RebuildFilterAuthorItems()
    {
        var search = FilterAuthorSearchText.Trim();
        var items = new List<HistoryFilterAuthor>();
        foreach (var name in FilteredAuthors)
        {
            if (search.Length > 0 && !name.Contains(search, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!_filterAuthorLookup.TryGetValue(name, out var item))
            {
                item = new HistoryFilterAuthor(name, _selectedFilterAuthors.Contains(name));
                item.SelectionChanged += OnFilterAuthorSelectionChanged;
                _filterAuthorLookup[name] = item;
            }
            else
            {
                item.SetSelectedSilently(_selectedFilterAuthors.Contains(name));
            }

            items.Add(item);
        }

        FilterAuthorItems = items;
    }

    private void ScheduleFilterApply()
    {
        if (_disposed)
        {
            return;
        }

        if (!_ui.CheckAccess())
        {
            _ui.Post(ScheduleFilterApply);
            return;
        }

        CancelAndDispose(ref _filterCancellation);
        var generation = ++_filterGeneration;
        var filter = BuildHistoryFilter();
        if (filter.IsEmpty)
        {
            _filterAwaitingApply = false;
            ApplyFilterCleared();
            return;
        }

        var source = _historySource;
        if (source is null)
        {
            _filterAwaitingApply = false;
            return;
        }

        _ui.Observe(StartFilterApplyAsync(source, filter, generation, CancellationToken.None), "Filter history");
    }

    private Task<bool> StartFilterApplyAsync(
        HistoryItemsSource source,
        HistoryFilter filter,
        int generation,
        CancellationToken historyToken)
    {
        _filterAwaitingApply = true;
        var cancellation = historyToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(historyToken)
            : new CancellationTokenSource();
        _filterCancellation = cancellation;
        var task = ApplyFilterAsync(source, filter, generation, cancellation.Token);
        _filterApplyTask = task;
        return task;
    }

    private async Task WaitForFilterScanAsync()
    {
        while (_filterAwaitingApply)
        {
            var task = _filterApplyTask;
            if (task is null || task.IsCompleted)
            {
                return;
            }

            await task;
        }
    }

    private bool MatchesActiveFilter(int index)
    {
        if (!HasActiveFilter)
        {
            return true;
        }

        if (_historySource is not { } source || index < 0 || index >= source.Count)
        {
            return false;
        }

        var filter = BuildHistoryFilter();
        return filter.IsEmpty || source.Index.FilterRange(filter, index, index + 1).Count > 0;
    }

    private async Task<bool> ApplyFilterAsync(HistoryItemsSource source, HistoryFilter filter, int generation, CancellationToken token)
    {
        try
        {
            var end = source.Index.Count;
            var matches = await Task.Run(() => source.Index.FilterRange(filter, 0, end, token), token).ConfigureAwait(false);
            if (FilterScanGateForTests is { } gate)
            {
                await gate(filter, token).ConfigureAwait(false);
            }

            if (token.IsCancellationRequested || generation != _filterGeneration)
            {
                if (token.IsCancellationRequested)
                {
                    await _ui.InvokeAsync(() =>
                    {
                        if (generation == _filterGeneration)
                        {
                            _filterAwaitingApply = false;
                        }
                    });
                }

                return false;
            }

            var applied = false;
            await _ui.InvokeAsync(() =>
            {
                if (generation != _filterGeneration)
                {
                    return;
                }

                if (token.IsCancellationRequested || _disposed || !ReferenceEquals(_historySource, source))
                {
                    _filterAwaitingApply = false;
                    return;
                }

                _filterMatches = new List<int>(matches);
                _filterMatchLookup = new HashSet<int>(matches);
                _filterMatchSource = source;
                AppendFilterMatchesFromRange(source, filter, end);
                _filterAwaitingApply = false;
                ApplyFilterToResultView();
                applied = true;
            });
            return applied;
        }
        catch (OperationCanceledException)
        {
            await _ui.InvokeAsync(() =>
            {
                if (generation == _filterGeneration)
                {
                    _filterAwaitingApply = false;
                }
            });
            return false;
        }
    }

    private void AppendFilterMatchesFromRange(HistoryItemsSource source, HistoryFilter filter, int startIndex)
    {
        var end = source.Index.Count;
        if (end <= startIndex)
        {
            return;
        }

        var rest = source.Index.FilterRange(filter, startIndex, end);
        if (rest.Count == 0)
        {
            return;
        }

        _filterMatches.AddRange(rest);
        _filterMatchLookup ??= [];
        foreach (var index in rest)
        {
            _filterMatchLookup.Add(index);
        }
    }

    private void ApplyFilterToResultView()
    {
        if (IsSearchActive)
        {
            if (_activeSearchSource is not null
                && _activeSearchSourceGeneration == _searchGeneration
                && ReferenceEquals(_activeSearchSource.Index, _historySource?.Index)
                && !_filterAwaitingApply)
            {
                if (_searchSourcePublished)
                {
                    var selectedSha = CommitDetails.SelectedCommit?.Sha;
                    var place = FirstVisibleRow?.Invoke();
                    ReplaceSearchIndicesPreservingSelection(_activeSearchSource, FilteredSearchIndices(), selectedSha, place);
                    UpdateSearchSummary();
                }
                else if (_searchResultsReady)
                {
                    TryPublishSearchResultSource(_activeSearchSource);
                }
            }

            OnPropertyChanged(nameof(HistoryEmptyMessage));
            return;
        }

        if (HasActiveFilter && _historySource is { } source)
        {
            var resultSource = BuildFilterSource(source, _filterMatches);
            _filterSource = resultSource;
            var selectedSha = CommitDetails.SelectedCommit?.Sha;
            var place = FirstVisibleRow?.Invoke();
            ShowResultSource(resultSource, selectedSha, place);
            UpdateFilterCountSummary();
            OnPropertyChanged(nameof(HistoryEmptyMessage));
        }
    }

    private void ApplyFilterCleared()
    {
        _filterMatches = [];
        _filterMatchLookup = null;
        _filterMatchSource = _historySource;
        _filterSource = null;

        if (IsSearchActive)
        {
            var isCurrentSearchSource = _activeSearchSource is not null
                && _activeSearchSourceGeneration == _searchGeneration
                && _historySource is not null
                && ReferenceEquals(_activeSearchSource.Index, _historySource.Index);
            if (_searchSourcePublished && isCurrentSearchSource)
            {
                var selectedSha = CommitDetails.SelectedCommit?.Sha;
                var place = FirstVisibleRow?.Invoke();
                ReplaceSearchIndicesPreservingSelection(_activeSearchSource!, _searchMatches, selectedSha, place);
                UpdateSearchSummary();
            }
            else if (_searchResultsReady && isCurrentSearchSource)
            {
                TryPublishSearchResultSource(_activeSearchSource!);
            }

            OnPropertyChanged(nameof(HistoryEmptyMessage));
            return;
        }

        if (_historySource is not null && !ReferenceEquals(HistoryItems, _historySource))
        {
            ShowHistoryAfterSearch(_historySource);
        }

        if (_historySource is not null)
        {
            SetFullHistorySummary();
        }

        ForgetPlaceBeforeSearch();
        OnPropertyChanged(nameof(HistoryEmptyMessage));
    }

    private List<int> FilteredSearchIndices()
    {
        if (_filterMatchLookup is null)
        {
            return new List<int>(_searchMatches);
        }

        var result = new List<int>(_searchMatches.Count);
        foreach (var index in _searchMatches)
        {
            if (_filterMatchLookup.Contains(index))
            {
                result.Add(index);
            }
        }

        return result;
    }

    private static SearchResultsSource BuildFilterSource(HistoryItemsSource source, IReadOnlyList<int> matches)
    {
        var result = new SearchResultsSource(source);
        result.AddIndices(matches);
        return result;
    }

    private void UpdateFilterCountSummary()
    {
        if (IsSearchActive)
        {
            return;
        }

        var count = _filterSource?.Count ?? _filterMatches.Count;
        HistorySummary = FormatHistoryCount(count);
    }

    private void SetFullHistorySummary()
    {
        if (_historySource is not null)
        {
            HistorySummary = FormatHistoryCount(_historySource.Count);
        }
    }

    private static string FormatHistoryCount(int count) =>
        count == 1 ? "1 commit" : $"{count:N0} commits";

    private void AppendFilteredBatch(HistoryItemsSource source, int startIndex, int endIndex)
    {
        if (!HasActiveFilter || IsSearchActive || _filterAwaitingApply || _filterSource is null
            || !ReferenceEquals(_filterSource.Index, source.Index)
            || !ReferenceEquals(_filterMatchSource, source))
        {
            return;
        }

        var matches = source.Index.FilterRange(BuildHistoryFilter(), startIndex, endIndex);
        if (matches.Count == 0)
        {
            return;
        }

        _filterMatches.AddRange(matches);
        _filterMatchLookup ??= [];
        foreach (var index in matches)
        {
            _filterMatchLookup.Add(index);
        }

        _filterSource.AddIndices(matches);
        UpdateFilterCountSummary();
    }

    private async Task ApplyResultViewAfterLoadAsync(HistoryItemsSource source, CancellationToken token)
    {
        RefreshFilterAuthors();
        if (HasActiveFilter)
        {
            CancelAndDispose(ref _filterCancellation);
            var generation = ++_filterGeneration;
            await StartFilterApplyAsync(source, BuildHistoryFilter(), generation, token);
        }
        else
        {
            CancelAndDispose(ref _filterCancellation);
            _filterGeneration++;
            _filterAwaitingApply = false;
            _filterMatches = [];
            _filterMatchLookup = null;
            _filterMatchSource = source;
            _filterSource = null;
        }

        await _ui.InvokeAsync(() =>
        {
            if (!token.IsCancellationRequested && (IsSearchActive || !string.IsNullOrWhiteSpace(SearchText)))
            {
                ScheduleSearch(SearchText);
            }
        });
    }

    private bool IsResultViewActive => IsSearchActive || HasActiveFilter;

    private void ShowResultSource(IList source, string? selectedSha, HistoryPlace? place, bool revealSelected = false)
    {
        HistoryRowsReplacing?.Invoke();
        try
        {
            CommitDetails.ResetCommitComparison();
            HistoryItems = source;
            if (selectedSha is not null
                && IndexOfSourceSha(source, selectedSha) is var index and >= 0
                && source[index] is HistoryRow row)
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
            HistoryRowsReplaced?.Invoke(revealSelected, place);
        }
    }

    private void ReplaceSearchIndicesPreservingSelection(
        SearchResultsSource source,
        IReadOnlyList<int> indices,
        string? selectedSha,
        HistoryPlace? place)
    {
        HistoryRowsReplacing?.Invoke();
        try
        {
            CommitDetails.ResetCommitComparison();
            source.ReplaceIndices(indices);
            HistoryItems = source;
            if (selectedSha is not null
                && source.IndexOfSha(selectedSha) is var index and >= 0
                && source[index] is HistoryRow row)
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
            HistoryRowsReplaced?.Invoke(false, place);
        }
    }

    private HistoryRow? DisplayedRowForSha(string sha)
    {
        if (HistoryItems is not IList shown)
        {
            return null;
        }

        var index = IndexOfSourceSha(shown, sha);
        return index >= 0 && index < shown.Count ? shown[index] as HistoryRow : null;
    }

    private static int IndexOfSourceSha(IList source, string sha) => source switch
    {
        HistoryItemsSource history => history.IndexOfSha(sha),
        SearchResultsSource results => results.IndexOfSha(sha),
        _ => -1,
    };
}
