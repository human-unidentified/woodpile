using System.Diagnostics;
using System.Text;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Woodpile.App.ViewModels;

public sealed partial class TabProgress : ObservableObject
{
    private const int MaxLogLines = 2000;
    private const int TrimLogLines = 1500;

    private readonly StringBuilder _buffer = new();
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _stopwatch = new();
    private int _lineCount;
    private bool _logDirty;
    private int _lastElapsedSeconds = -1;

    public TabProgress()
    {
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _timer.Tick += (_, _) => OnTimerTick();
    }

    [ObservableProperty]
    private bool _isVisible;

    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _detail = string.Empty;

    [ObservableProperty]
    private string _log = string.Empty;

    [ObservableProperty]
    private bool _showOutput;

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    private bool _succeeded;

    [ObservableProperty]
    private string _elapsed = "0:00";

    [ObservableProperty]
    private int _stepIndex;

    [ObservableProperty]
    private int _stepCount;

    [ObservableProperty]
    private string _stepText = string.Empty;

    public CancellationTokenSource Cancellation { get; private set; } = new();

    public bool HasStep => StepCount > 0 && !string.IsNullOrEmpty(StepText);

    public string StepLabel => HasStep ? $"Step {StepIndex} of {StepCount}: {StepText}" : string.Empty;

    public bool HasError => Error is not null;

    public bool HasPendingError => HasError && IsVisible;

    public bool ShowLog => ShowOutput || HasError;

    partial void OnShowOutputChanged(bool value) => OnPropertyChanged(nameof(ShowLog));

    partial void OnIsVisibleChanged(bool value) => OnPropertyChanged(nameof(HasPendingError));

    partial void OnStepIndexChanged(int value) => OnPropertyChanged(nameof(StepLabel));

    partial void OnStepCountChanged(int value)
    {
        OnPropertyChanged(nameof(StepLabel));
        OnPropertyChanged(nameof(HasStep));
    }

    partial void OnStepTextChanged(string value)
    {
        OnPropertyChanged(nameof(StepLabel));
        OnPropertyChanged(nameof(HasStep));
    }

    partial void OnErrorChanged(string? value)
    {
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(HasPendingError));
        OnPropertyChanged(nameof(ShowLog));
    }

    public void Begin(string title, string detail)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Begin(title, detail));
            return;
        }

        _buffer.Clear();
        _lineCount = 0;
        _logDirty = false;
        _lastElapsedSeconds = -1;
        Title = title;
        Detail = detail;
        Log = string.Empty;
        Error = null;
        Succeeded = false;
        Elapsed = "0:00";
        StepIndex = 0;
        StepCount = 0;
        StepText = string.Empty;
        IsRunning = true;
        IsVisible = true;
        Cancellation = new CancellationTokenSource();
        _stopwatch.Restart();
        _timer.Start();
    }

    public void Append(string chunk)
    {
        if (string.IsNullOrEmpty(chunk))
        {
            return;
        }

        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Append(chunk));
            return;
        }

        _buffer.Append(chunk);
        _lineCount += CountNewLines(chunk);
        TrimLog();
        _logDirty = true;
    }

    public void Complete(string? error)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Complete(error));
            return;
        }

        _stopwatch.Stop();
        _timer.Stop();
        Elapsed = FormatElapsed(_stopwatch.Elapsed);
        IsRunning = false;
        Succeeded = string.IsNullOrEmpty(error);
        Error = Succeeded ? null : error;
        Append(Succeeded ? "\nCompleted successfully.\n" : $"\n{error}\n");
        FlushLog();
    }

    public void Dismiss()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(Dismiss);
            return;
        }

        _timer.Stop();
        _stopwatch.Stop();
        FlushLog();
        IsRunning = false;
        IsVisible = false;
    }

    public void SetStep(int stepIndex, int stepCount, string stepText)
    {
        StepIndex = stepIndex;
        StepCount = Math.Max(1, stepCount);
        StepText = stepText;
        Append($"[{stepIndex}/{stepCount}] {stepText}\n");
    }

    public void Cancel() => Cancellation.Cancel();

    private void OnTimerTick()
    {
        if (_logDirty)
        {
            FlushLog();
        }

        if (!IsRunning)
        {
            return;
        }

        var seconds = (int)_stopwatch.Elapsed.TotalSeconds;
        if (seconds != _lastElapsedSeconds)
        {
            _lastElapsedSeconds = seconds;
            Elapsed = FormatElapsed(_stopwatch.Elapsed);
        }
    }

    private void FlushLog()
    {
        _logDirty = false;
        Log = _buffer.ToString();
    }

    private void TrimLog()
    {
        if (_lineCount <= MaxLogLines)
        {
            return;
        }

        var removeLines = _lineCount - TrimLogLines;
        var removeChars = 0;
        for (var index = 0; index < _buffer.Length && removeLines > 0; index++)
        {
            if (_buffer[index] == '\n')
            {
                removeLines--;
                if (removeLines == 0)
                {
                    removeChars = index + 1;
                }
            }
        }

        if (removeChars > 0)
        {
            _buffer.Remove(0, removeChars);
            _lineCount = TrimLogLines;
        }
    }

    private static int CountNewLines(string text)
    {
        var count = 0;
        foreach (var character in text)
        {
            if (character == '\n')
            {
                count++;
            }
        }

        return count;
    }

    private static string FormatElapsed(TimeSpan elapsed) =>
        elapsed.TotalHours >= 1
            ? $"{(int)elapsed.TotalHours}:{elapsed.Minutes:00}:{elapsed.Seconds:00}"
            : $"{elapsed.Minutes}:{elapsed.Seconds:00}";
}
