using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.ExceptionServices;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

public sealed partial class RepoBrowserViewModel
{
    private static readonly TimeSpan HistoryOptimizeDelay = TimeSpan.FromSeconds(2);

    private readonly Func<CancellationToken, Task<RepositoryHealth>> _readHealth;
    private bool _showHistoryOptimizeHint;
    private bool _isOptimizingHistory;
    private IUiTimer? _historyOptimizeTimer;
    private CancellationTokenSource? _historyOptimizeHealthCancellation;
    private long _historyOptimizeRun;
    private bool _historyOptimizeRunActive;
    private bool _historyOptimizeTimerActive;
    private bool _historyOptimizeTimerFired;

    public bool ShowHistoryOptimizeHint
    {
        get => _showHistoryOptimizeHint;
        private set
        {
            if (_showHistoryOptimizeHint == value)
            {
                return;
            }

            _showHistoryOptimizeHint = value;
            OnPropertyChanged(nameof(ShowHistoryOptimizeHint));
            OnPropertyChanged(nameof(CanOptimizeHistory));
        }
    }

    public bool IsOptimizingHistory
    {
        get => _isOptimizingHistory;
        private set
        {
            if (_isOptimizingHistory == value)
            {
                return;
            }

            _isOptimizingHistory = value;
            OnPropertyChanged(nameof(IsOptimizingHistory));
            OnPropertyChanged(nameof(CanOptimizeHistory));
        }
    }

    public bool CanOptimizeHistory => ShowHistoryOptimizeHint && !IsOptimizingHistory;

    public async Task OptimizeHistoryAsync()
    {
        if (_disposed || !CanOptimizeHistory || _dependencies?.OptimizeAsync is not { } optimize)
        {
            return;
        }

        if (!CanShowHistoryOptimizeHint())
        {
            CancelHistoryOptimizeWork(hideHint: true);
            return;
        }

        var context = CaptureHistoryOptimizeContext();
        CancelHistoryOptimizeWork(hideHint: true);
        IsOptimizingHistory = true;
        Exception? failure = null;
        try
        {
            await optimize();
        }
        catch (Exception exception)
        {
            failure = exception;
        }
        finally
        {
            IsOptimizingHistory = false;
        }

        if (failure is null)
        {
            await ReconcileHistoryOptimizeAfterOptimizeAsync(context);
            return;
        }

        try
        {
            await ReconcileHistoryOptimizeAfterOptimizeAsync(context);
        }
        catch (Exception)
        {
        }

        ExceptionDispatchInfo.Throw(failure);
    }

    private void OnHistoryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FileHistoryViewModel.IsLoading)
            or nameof(FileHistoryViewModel.HasReachedEnd)
            or nameof(FileHistoryViewModel.CanRetry)
            or nameof(FileHistoryViewModel.IsOpen))
        {
            NotifyHistoryDisplayChanged();
            SyncHistoryOptimizeState();
        }
    }

    private void OnHistoryEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_disposed || _history is not { } history)
        {
            return;
        }

        NotifyHistoryDisplayChanged();
        if (history.Entries.Count > 0)
        {
            CancelHistoryOptimizeWork(hideHint: true);
            return;
        }

        if (history.IsLoading)
        {
            if (!_historyOptimizeRunActive)
            {
                BeginHistoryOptimizeRun();
            }

            TryScheduleHistoryOptimizeTimer();
        }
        else
        {
            EndHistoryOptimizeRun();
        }
    }

    private void BeginHistoryOptimizeRun()
    {
        _historyOptimizeRun++;
        _historyOptimizeRunActive = true;
        _historyOptimizeTimerFired = false;
        CancelHistoryOptimizeWork(hideHint: true);
    }

    private void EndHistoryOptimizeRun()
    {
        CancelHistoryOptimizeWork(hideHint: true);
        _historyOptimizeRunActive = false;
    }

    private void CancelHistoryOptimizeWork(bool hideHint)
    {
        if (_historyOptimizeTimerActive)
        {
            _historyOptimizeTimer?.Stop();
            _historyOptimizeTimerActive = false;
        }

        CancellationSources.CancelAndDispose(ref _historyOptimizeHealthCancellation);
        if (hideHint)
        {
            ShowHistoryOptimizeHint = false;
        }
    }

    private void SyncHistoryOptimizeState()
    {
        if (_disposed || _history is not { } history)
        {
            EndHistoryOptimizeRun();
            return;
        }

        if (!history.IsLoading)
        {
            EndHistoryOptimizeRun();
            return;
        }

        if (!_historyOptimizeRunActive)
        {
            BeginHistoryOptimizeRun();
        }

        TryScheduleHistoryOptimizeTimer();
    }

    private void TryScheduleHistoryOptimizeTimer()
    {
        if (_disposed
            || !_historyOptimizeRunActive
            || _historyOptimizeTimerActive
            || _historyOptimizeTimerFired
            || !IsHistoryOptimizeRunCandidate())
        {
            return;
        }

        _historyOptimizeTimer ??= _dependencies!.Ui.CreateTimer(HistoryOptimizeDelay, OnHistoryOptimizeTimerTick);
        _historyOptimizeTimer.Interval = HistoryOptimizeDelay;
        _historyOptimizeTimer.Start();
        _historyOptimizeTimerActive = true;
    }

    private void OnHistoryOptimizeTimerTick()
    {
        if (_disposed || !_historyOptimizeTimerActive)
        {
            return;
        }

        _historyOptimizeTimer?.Stop();
        _historyOptimizeTimerActive = false;
        if (_historyOptimizeTimerFired || !IsHistoryOptimizeRunCandidate())
        {
            CancelHistoryOptimizeWork(hideHint: true);
            return;
        }

        _historyOptimizeTimerFired = true;
        if (IsOptimizingHistory)
        {
            return;
        }

        StartHistoryOptimizeHealthRead();
    }

    private void StartHistoryOptimizeHealthRead()
    {
        if (IsOptimizingHistory || !IsHistoryOptimizeRunCandidate())
        {
            return;
        }

        var context = CaptureHistoryOptimizeContext();
        CancellationSources.CancelAndDispose(ref _historyOptimizeHealthCancellation);
        var cancellation = new CancellationTokenSource();
        _historyOptimizeHealthCancellation = cancellation;
        _observeChild(CheckHistoryHealthAsync(context, cancellation));
    }

    private async Task CheckHistoryHealthAsync(
        HistoryOptimizeContext context,
        CancellationTokenSource cancellation)
    {
        var token = cancellation.Token;
        RepositoryHealth? health = null;
        try
        {
            try
            {
                health = await _readHealth(token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                return;
            }

            if (token.IsCancellationRequested)
            {
                return;
            }

            await _dependencies!.Ui.InvokeAsync(() =>
            {
                if (!ReferenceEquals(_historyOptimizeHealthCancellation, cancellation)
                    || token.IsCancellationRequested
                    || IsOptimizingHistory
                    || !IsHistoryOptimizeRunCandidate(context))
                {
                    return;
                }

                ShowHistoryOptimizeHint = health is not null
                    && health.HasChangedPathFiltersKnown
                    && !health.HasChangedPathFilters;
            });
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_historyOptimizeHealthCancellation, cancellation))
            {
                _historyOptimizeHealthCancellation = null;
            }

            cancellation.Dispose();
        }
    }

    private async Task CheckHistoryHealthAsync(HistoryOptimizeContext context)
    {
        if (!CanShowHistoryOptimizeHint(context))
        {
            return;
        }

        CancellationSources.CancelAndDispose(ref _historyOptimizeHealthCancellation);
        var cancellation = new CancellationTokenSource();
        _historyOptimizeHealthCancellation = cancellation;
        await CheckHistoryHealthAsync(context, cancellation);
    }

    private async Task ReconcileHistoryOptimizeAfterOptimizeAsync(HistoryOptimizeContext optimized)
    {
        if (_disposed)
        {
            return;
        }

        if (IsHistoryOptimizeRunCandidate(optimized))
        {
            await CheckHistoryHealthAsync(optimized);
            return;
        }

        if (IsOptimizingHistory || !IsHistoryOptimizeRunCandidate())
        {
            return;
        }

        if (_historyOptimizeTimerActive)
        {
            return;
        }

        if (_historyOptimizeTimerFired)
        {
            await CheckHistoryHealthAsync(CaptureHistoryOptimizeContext());
            return;
        }

        TryScheduleHistoryOptimizeTimer();
    }

    private bool CanShowHistoryOptimizeHint(HistoryOptimizeContext? expected = null) =>
        !IsOptimizingHistory && IsHistoryOptimizeRunCandidate(expected);

    private bool IsHistoryOptimizeRunCandidate(HistoryOptimizeContext? expected = null)
    {
        if (_disposed
            || _detailMode != BrowserDetailMode.History
            || _dependencies?.OptimizeAsync is null
            || _history is not { } history
            || !_historyOptimizeRunActive
            || _historyQuery is null
            || _historyReference != _published
            || !history.IsLoading
            || history.HasReachedEnd
            || history.CanRetry
            || history.Entries.Count > 0)
        {
            return false;
        }

        return expected is null
            || (expected.Run == _historyOptimizeRun
                && ReferenceEquals(expected.History, history)
                && expected.Query == _historyQuery
                && expected.Reference == _historyReference
                && expected.ContextVersion == _historyContextVersion
                && expected.DetailMode == _detailMode);
    }

    private HistoryOptimizeContext CaptureHistoryOptimizeContext() =>
        new(
            _historyOptimizeRun,
            _history,
            _historyQuery,
            _historyReference,
            _historyContextVersion,
            _detailMode);

    private void ResetHistoryOptimizeOnRelease()
    {
        _historyOptimizeRun++;
        _historyOptimizeRunActive = false;
        _historyOptimizeTimerFired = false;
        CancelHistoryOptimizeWork(hideHint: true);
        IsOptimizingHistory = false;
        _historyOptimizeTimer = null;
    }

    private sealed record HistoryOptimizeContext(
        long Run,
        FileHistoryViewModel? History,
        PathHistoryQuery? Query,
        BrowserReference? Reference,
        long ContextVersion,
        BrowserDetailMode DetailMode);
}
