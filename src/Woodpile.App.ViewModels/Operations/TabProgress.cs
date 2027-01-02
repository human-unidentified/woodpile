using System.Diagnostics;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Woodpile.App.ViewModels;

public sealed partial class TabProgress : ObservableObject
{
    private const int MaxLogLines = 2000;
    private const int TrimLogLines = 1500;

    private readonly StringBuilder _buffer = new();
    private readonly IUiDispatcher _ui;
    private readonly IUiTimer _timer;
    private readonly Stopwatch _stopwatch = new();
    private int _lineCount;
    private bool _logDirty;
    private bool _pendingCr;
    private int _lastElapsedSeconds = -1;
    private TaskCompletionSource _idle = new();

    public TabProgress(IUiDispatcher ui)
    {
        _ui = ui;
        _idle.SetResult();
        _timer = ui.CreateTimer(TimeSpan.FromMilliseconds(100), OnTimerTick);
    }

    [ObservableProperty]
    private bool _isVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsBusySign))]
    private bool _isRunning;

    /// <summary>The user clicked again while the tab still reads the repository for a dialog.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsBusySign))]
    private bool _isPreparingDialog;

    public bool ShowsBusySign => IsRunning || IsPreparingDialog;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _detail = string.Empty;

    [ObservableProperty]
    private string _log = string.Empty;

    [ObservableProperty]
    private bool _showOutput;

    /// <summary>The user must read the output, so the sheet stays open after a success too.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLog))]
    private bool _keepOpen;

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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CancelToolTip))]
    private bool _isStopping;

    public CancellationTokenSource Cancellation { get; private set; } = new();

    public ProgressKind Kind { get; private set; }

    public bool StopRequested { get; private set; }

    public bool IsQueued { get; set; }

    public bool IsClosing { get; set; }

    public string? CancelToolTip => IsStopping ? ProgressStopText.WaitingHint : null;

    public bool HasStep => StepCount > 0 && !string.IsNullOrEmpty(StepText);

    public string StepLabel => HasStep ? $"Step {StepIndex} of {StepCount}: {StepText}" : string.Empty;

    public bool HasError => Error is not null;

    public bool HasPendingError => HasError && IsVisible;

    public bool ShowLog => ShowOutput || KeepOpen || HasError;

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

    public void Begin(string title, string detail, ProgressKind kind = ProgressKind.Local)
    {
        if (!_ui.CheckAccess())
        {
            _ui.Post(() => Begin(title, detail, kind));
            return;
        }

        _buffer.Clear();
        _lineCount = 0;
        _logDirty = false;
        _pendingCr = false;
        _lastElapsedSeconds = -1;
        Title = title;
        Detail = detail;
        Log = string.Empty;
        Error = null;
        KeepOpen = false;
        Succeeded = false;
        Elapsed = "0:00";
        StepIndex = 0;
        StepCount = 0;
        StepText = string.Empty;
        Kind = kind;
        StopRequested = false;
        IsStopping = false;
        IsQueued = false;
        _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        IsRunning = true;
        IsVisible = true;
        Cancellation.Dispose();
        Cancellation = new CancellationTokenSource();
        _stopwatch.Restart();
        _timer.Start();
    }

    /// <summary>For a command with more than one step: what Stop can do changes with the step.</summary>
    public void ChangeKind(ProgressKind kind)
    {
        if (!_ui.CheckAccess())
        {
            _ui.Post(() => ChangeKind(kind));
            return;
        }

        Kind = kind;
    }

    public void Append(string chunk)
    {
        if (string.IsNullOrEmpty(chunk))
        {
            return;
        }

        if (!_ui.CheckAccess())
        {
            _ui.Post(() => Append(chunk));
            return;
        }

        foreach (var character in chunk)
        {
            if (_pendingCr)
            {
                _pendingCr = false;
                if (character == '\n')
                {
                    _buffer.Append('\n');
                    _lineCount++;
                    continue;
                }

                RemoveCurrentLine();
            }

            if (character == '\r')
            {
                _pendingCr = true;
                continue;
            }

            if (character == '\n')
            {
                _lineCount++;
            }

            _buffer.Append(character);
        }

        TrimLog();
        _logDirty = true;
    }

    // The output of git is often in the log already. The error can add a hint after an empty line.
    private string NotShownPart(string error)
    {
        // The text as Append keeps it: a carriage return starts the line again.
        var text = string.Join('\n', error.Split('\n').Select(line => line.TrimEnd('\r')).Select(line => line[(line.LastIndexOf('\r') + 1)..]));
        var log = "\n" + _buffer;
        if (log.Contains($"\n{text}\n", StringComparison.Ordinal))
        {
            return string.Empty;
        }

        var hint = text.LastIndexOf("\n\n", StringComparison.Ordinal);
        return hint > 0 && log.Contains($"\n{text[..hint]}\n", StringComparison.Ordinal) ? text[(hint + 2)..] : error;
    }

    private void RemoveCurrentLine()
    {
        var index = _buffer.Length - 1;
        while (index >= 0 && _buffer[index] != '\n')
        {
            index--;
        }

        if (index < 0)
        {
            _buffer.Clear();
        }
        else
        {
            _buffer.Length = index + 1;
        }
    }

    public void Complete(string? error)
    {
        if (!_ui.CheckAccess())
        {
            _ui.Post(() => Complete(error));
            return;
        }

        _stopwatch.Stop();
        _timer.Stop();
        Elapsed = FormatElapsed(_stopwatch.Elapsed);
        IsRunning = false;
        IsStopping = false;
        Succeeded = string.IsNullOrEmpty(error);
        Error = Succeeded ? null : error;
        if (!Succeeded)
        {
            ShowOutput = true;
        }

        if (Succeeded)
        {
            Append("\nCompleted successfully.\n");
        }
        else if (NotShownPart(error!) is { Length: > 0 } rest)
        {
            Append($"\n{rest}\n");
        }

        FlushLog();
        _idle.TrySetResult();
    }

    public void Dismiss()
    {
        if (!_ui.CheckAccess())
        {
            _ui.Post(Dismiss);
            return;
        }

        _timer.Stop();
        _stopwatch.Stop();
        FlushLog();
        IsRunning = false;
        IsStopping = false;
        IsVisible = false;
        _idle.TrySetResult();
    }

    public void SetStep(int stepIndex, int stepCount, string stepText)
    {
        StepIndex = stepIndex;
        StepCount = Math.Max(1, stepCount);
        StepText = stepText;
        Append($"[{stepIndex}/{stepCount}] {stepText}\n");
    }

    /// <summary>Shows a step that git reports in its own output.</summary>
    public void ShowStep(int stepIndex, int stepCount, string stepText)
    {
        if (!_ui.CheckAccess())
        {
            _ui.Post(() => ShowStep(stepIndex, stepCount, stepText));
            return;
        }

        StepIndex = stepIndex;
        StepCount = stepCount;
        StepText = stepText;
    }

    public void Cancel() => Cancellation.Cancel();

    public void RequestStop()
    {
        if (!IsRunning || StopRequested)
        {
            return;
        }

        StopRequested = true;
        IsStopping = true;
        Cancellation.Cancel();
    }

    public Task WhenIdleAsync() => _idle.Task;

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

    private static string FormatElapsed(TimeSpan elapsed) =>
        elapsed.TotalHours >= 1
            ? $"{(int)elapsed.TotalHours}:{elapsed.Minutes:00}:{elapsed.Seconds:00}"
            : $"{elapsed.Minutes}:{elapsed.Seconds:00}";
}
