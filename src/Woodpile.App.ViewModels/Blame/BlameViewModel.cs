using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Blame;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Platform.Text;

namespace Woodpile.App.ViewModels;

public sealed partial class BlameViewModel : ViewModelBase, IDisposable
{
    private const string MissingIgnoreRevsMarker = "could not open object name list";
    private static readonly TimeSpan SlowBlameDelay = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan BatchInterval = TimeSpan.FromMilliseconds(50);
    private static readonly GitOptions ConfigOptions = new() { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 };

    private readonly RepoSession _session;
    private readonly BlameOps _operations;
    private readonly SyntaxService _syntax;
    private readonly Action<string> _showCommit;
    private readonly BlameCache _cache = new();
    private readonly BlameNavigation _navigation = new();
    private readonly IUiDispatcher _ui;
    private readonly IUiTimer _batchTimer;
    private readonly Dictionary<string, string> _messages = new(StringComparer.Ordinal);
    private readonly HashSet<string> _messageRequests = new(StringComparer.Ordinal);
    private readonly HashSet<CancellationTokenSource> _messageCancellations = [];
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _loadCancellation;
    private LoadRun? _run;
    private IReadOnlyList<string> _ignoreRevsFiles = [];
    private bool _disposed;
    private int _fileVersion;

    [ObservableProperty]
    private string _path = string.Empty;

    [ObservableProperty]
    private string _revisionText = string.Empty;

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<string>? _lines;

    [ObservableProperty]
    private BlameModel? _model;

    /// <summary>The selected line, 1-based. 0 means no line.</summary>
    [ObservableProperty]
    private int _currentLine;

    [NotifyPropertyChangedFor(nameof(IsReady), nameof(HasStateMessage), nameof(CanAnnotateAnyway))]
    [ObservableProperty]
    private BlameState _state;

    [ObservableProperty]
    private string _stateMessage = string.Empty;

    [ObservableProperty]
    private bool _ignoreWhitespace;

    [ObservableProperty]
    private bool _detectMovedLines;

    [ObservableProperty]
    private bool _ignoreRevsDisabled;

    [ObservableProperty]
    private bool _showOptimizeHint;

    [ObservableProperty]
    private bool _isFindVisible;

    [ObservableProperty]
    private string _findText = string.Empty;

    [ObservableProperty]
    private string _findStatus = string.Empty;

    [ObservableProperty]
    private bool _canGoBack;

    [ObservableProperty]
    private bool _canGoForward;

    public BlameViewModel(RepoSession session, IUiDispatcher ui, SyntaxService syntax, Action<string> showCommit)
    {
        _syntax = syntax;
        _ui = ui;
        _session = session;
        _operations = new BlameOps(session.Runner);
        _showCommit = showCommit;
        _batchTimer = ui.CreateTimer(BatchInterval, DrainRun);
        FileList.Chosen += item => _ui.Observe(ShowFileAsync(item), "Blame file");
    }

    public BlameFilesViewModel FileList { get; } = new();

    public event EventHandler? CloseRequested;

    /// <summary>Raised when the user asks to optimize the repository. The window that shows the view runs the existing Optimize action.</summary>
    public event EventHandler? OptimizeRequested;

    /// <summary>Asks the view to select a line (1-based) and scroll to it.</summary>
    public event EventHandler<int>? ScrollRequested;

    /// <summary>Asks the view to show a found text: line (1-based), character (0-based), length.</summary>
    public event Action<int, int, int>? MatchScrollRequested;

    /// <summary>Raised on the UI thread when the full message of a commit has been read.</summary>
    public event EventHandler<string>? CommitMessageLoaded;

    /// <summary>
    /// Asks the window that shows the view to open the commit in history.
    /// When nobody listens, the commit SHA goes to the old callback.
    /// </summary>
    public event EventHandler<BlameCommit>? ShowCommitRequested;

    public bool IsReady => State == BlameState.Ready;

    /// <summary>False in a window that does not show History of a commit yet.</summary>
    public bool ShowCommitEnabled { get; set; } = true;

    public bool HasStateMessage => State != BlameState.Ready && State != BlameState.Idle;

    public bool CanAnnotateAnyway => State == BlameState.TooLarge;

    public bool HasIgnoreRevs => _ignoreRevsFiles.Count > 0;

    public string IgnoreRevsText => $"Ignoring revisions from {string.Join(", ", _ignoreRevsFiles)}";

    public BlameCommit? CurrentCommit =>
        Model is { } model && CurrentLine > 0 && CurrentLine <= model.LineCount ? model.CommitAt(CurrentLine - 1) : null;

    public bool CanBlamePrevious => CurrentCommit is { PreviousSha: not null, PreviousPath: not null };

    public string? CurrentLineText =>
        Lines is { } lines && CurrentLine > 0 && CurrentLine <= lines.Count ? lines[CurrentLine - 1].TrimEnd('\r') : null;

    public async Task OpenAsync(BlameTarget target)
    {
        if (_disposed)
        {
            return;
        }

        _navigation.Push(target, CurrentLine);
        UpdateNavigation();
        await LoadAsync(target, allowLarge: false);
    }

    /// <summary>Opens Blame with a list of files next to it.</summary>
    public Task OpenFromListAsync(IReadOnlyList<BlameFileItem> files, string path, bool fromChanges) =>
        !_disposed && FileList.Show(files, path, fromChanges) is { } file ? ShowFileAsync(file) : Task.CompletedTask;

    [RelayCommand]
    private void Optimize() => OptimizeRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private async Task GoBackAsync()
    {
        if (_navigation.Back(CurrentLine) is { } target)
        {
            UpdateNavigation();
            await LoadAsync(target, allowLarge: false);
        }
    }

    [RelayCommand]
    private async Task GoForwardAsync()
    {
        if (_navigation.Forward(CurrentLine) is { } target)
        {
            UpdateNavigation();
            await LoadAsync(target, allowLarge: false);
        }
    }

    /// <summary>Opens the file as it was before the commit of the current line. The line keeps its place.</summary>
    [RelayCommand]
    public async Task BlamePreviousAsync()
    {
        if (CurrentCommit is { PreviousSha: { } sha, PreviousPath: { } path } && Model is { } model)
        {
            var sourceLine = model.SourceLineAt(CurrentLine - 1);
            await OpenAsync(new BlameTarget(path, sha, sourceLine > 0 ? sourceLine : null));
        }
    }

    [RelayCommand]
    private async Task AnnotateAnywayAsync()
    {
        if (_navigation.Current is { } target)
        {
            await LoadAsync(target with { Line = CurrentLine > 0 ? CurrentLine : null }, allowLarge: true);
        }
    }

    /// <summary>Stops all work and forgets the file. Call it when the view closes.</summary>
    public void Reset()
    {
        _fileVersion++;
        FileList.Clear();
        CancelLoad();
        CancelMessageReads();
        _navigation.Clear();
        UpdateNavigation();
        Model = null;
        Lines = null;
        CurrentLine = 0;
        State = BlameState.Idle;
        StateMessage = string.Empty;
        ShowOptimizeHint = false;
        IsFindVisible = false;
        FindText = string.Empty;
        StatusText = string.Empty;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Reset();
        _lifetime.Cancel();
        _lifetime.Dispose();
        CloseRequested = null;
        OptimizeRequested = null;
        ScrollRequested = null;
        MatchScrollRequested = null;
        CommitMessageLoaded = null;
        ShowCommitRequested = null;
    }

    /// <summary>
    /// Gives the full commit message for the tooltip, or null while it is not read yet.
    /// The first call starts the read. <see cref="CommitMessageLoaded"/> tells when it is done.
    /// </summary>
    public string? GetCommitMessage(BlameCommit commit)
    {
        if (_disposed)
        {
            return null;
        }

        if (_messages.TryGetValue(commit.Sha, out var message))
        {
            return message;
        }

        if (!commit.IsUncommitted && _messageRequests.Add(commit.Sha))
        {
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            _messageCancellations.Add(cancellation);
            _ui.Observe(ReadMessageAsync(commit.Sha, cancellation), "Read commit message");
        }

        return null;
    }

    public void ShowCommit(string sha)
    {
        if (ShowCommitEnabled)
        {
            _showCommit(sha);
        }
    }

    public void ShowCommit(BlameCommit commit)
    {
        if (_disposed || !ShowCommitEnabled || commit.IsUncommitted)
        {
            return;
        }

        if (ShowCommitRequested is { } handler)
        {
            handler(this, commit);
            return;
        }

        _showCommit(commit.Sha);
    }

    /// <summary>Selects a line (1-based) and scrolls to it. A number outside the file moves to the nearest line.</summary>
    public void GoToLine(int line) => SelectLine(line);

    /// <summary>Selects the next (or previous) line that contains <see cref="FindText"/>, ignoring case. The search wraps around.</summary>
    public void Find(bool forward)
    {
        if (Lines is not { Count: > 0 } lines || FindText.Length == 0)
        {
            FindStatus = string.Empty;
            return;
        }

        var matches = new List<int>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Contains(FindText, StringComparison.OrdinalIgnoreCase))
            {
                matches.Add(i);
            }
        }

        if (matches.Count == 0)
        {
            FindStatus = "No matches";
            return;
        }

        var current = CurrentLine - 1;
        var target = forward
            ? matches.FirstOrDefault(line => line > current, matches[0])
            : matches.LastOrDefault(line => line < current, matches[^1]);
        FindStatus = $"{matches.IndexOf(target) + 1} of {matches.Count}";
        CurrentLine = target + 1;
        MatchScrollRequested?.Invoke(
            CurrentLine, lines[target].IndexOf(FindText, StringComparison.OrdinalIgnoreCase), FindText.Length);
    }

    /// <summary>Reads the diff that the commit made to the file. A failure gives one line of text, not an exception.</summary>
    public async Task<IReadOnlyList<DiffLine>> ReadChangeAsync(
        BlameCommit commit,
        bool showsAll = false,
        CancellationToken cancellationToken = default)
    {
        var oldPath = commit.PreviousPath is { } previous && !string.Equals(previous, commit.Path, StringComparison.Ordinal) ? previous : null;
        try
        {
            var files = await new FileHistoryOps(_session.Runner)
                .ReadCommitDiffAsync(
                    _session.RepoPath,
                    commit.Sha,
                    commit.Path,
                    oldPath,
                    maxFileBytes: showsAll ? null : DiffParser.MaxFileDiffBytes,
                    cancellationToken: cancellationToken);
            var (lines, sources, _) = PreviewDiffLines.Build(files, "No changes for this file.", nameOneFile: false);
            return _syntax.Attach(new SyntaxRepository(_session.RepoPath, _session.Runner), lines, sources);
        }
        catch (GitException)
        {
            return [new DiffLine(DiffLineKind.Message, null, null, "Could not read the change. Details are in the command log.")];
        }
    }

    public void ShowNotice(string text) => StatusText = text;

    partial void OnIgnoreWhitespaceChanged(bool value) => ReloadForOptions();

    partial void OnDetectMovedLinesChanged(bool value) => ReloadForOptions();

    partial void OnIgnoreRevsDisabledChanged(bool value) => ReloadForOptions();

    partial void OnFindTextChanged(string value) => FindStatus = string.Empty;

    private BlameOptions CurrentOptions() => new()
    {
        IgnoreWhitespace = IgnoreWhitespace,
        DetectMovedLines = DetectMovedLines,
        DisableIgnoreRevsFile = IgnoreRevsDisabled,
    };

    private void ReloadForOptions()
    {
        if (_navigation.Current is not { } target || State == BlameState.Idle)
        {
            return;
        }

        var line = CurrentLine > 0 ? CurrentLine : target.Line;
        _ui.Observe(LoadAsync(target with { Line = line }, allowLarge: false), "Reload blame");
    }

    // Another file starts a new history of Back and Forward.
    private async Task ShowFileAsync(BlameFileItem file)
    {
        var version = ++_fileVersion;
        CancelLoad();
        _navigation.Clear();
        UpdateNavigation();
        FindStatus = string.Empty;
        var target = file.Target;
        var reason = file.Reason;
        if (target?.Sha == BlameTargetRule.Head)
        {
            var head = await _session.ReadHeadAsync();
            if (version != _fileVersion)
            {
                return;
            }

            target = head.Sha is { } sha ? target with { Sha = sha } : null;
            reason = "The file was never committed.";
        }

        if (target is null)
        {
            ShowUnavailable(file.Path, reason!);
            return;
        }

        await OpenAsync(target);
    }

    private void ShowUnavailable(string path, string reason)
    {
        Path = path;
        RevisionText = string.Empty;
        Model = null;
        Lines = null;
        CurrentLine = 0;
        StatusText = string.Empty;
        ShowOptimizeHint = false;
        StateMessage = reason;
        State = BlameState.Unavailable;
    }

    private void UpdateNavigation()
    {
        CanGoBack = _navigation.CanGoBack;
        CanGoForward = _navigation.CanGoForward;
        GoBackCommand.NotifyCanExecuteChanged();
        GoForwardCommand.NotifyCanExecuteChanged();
    }

    private void CancelLoad()
    {
        _batchTimer.Stop();
        _run = null;
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _loadCancellation = null;
    }

    private async Task LoadAsync(BlameTarget target, bool allowLarge)
    {
        CancelLoad();
        var cancellation = new CancellationTokenSource();
        _loadCancellation = cancellation;
        var token = cancellation.Token;

        Path = target.Path;
        RevisionText = target.Sha is null ? "working copy" : $"at {ShaText.ShortSha(target.Sha)}";
        Model = null;
        Lines = null;
        CurrentLine = 0;
        StatusText = string.Empty;
        ShowOptimizeHint = false;
        StateMessage = "Loading...";
        State = BlameState.Loading;

        var options = CurrentOptions();
        try
        {
            var ignoreRevsTask = ReadIgnoreRevsFilesAsync(token);
            var key = new BlameCacheKey(target.Sha ?? string.Empty, target.Path, options.IgnoreWhitespace, options.DetectMovedLines, !options.DisableIgnoreRevsFile);
            if (target.Sha is not null && _cache.TryGet(key, out var cached))
            {
                await ignoreRevsTask;
                token.ThrowIfCancellationRequested();
                ShowResult(target, cached);
                return;
            }

            var content = await _operations.ReadContentAsync(_session.RepoPath, target.Sha, target.Path, allowLarge, token);
            await ignoreRevsTask;
            token.ThrowIfCancellationRequested();
            if (content.Kind != BlameContentKind.Text)
            {
                ShowContentState(content);
                return;
            }

            var result = await AnnotateAsync(target, content, options, token);
            if (target.Sha is not null)
            {
                _cache.Add(key, result);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            if (!token.IsCancellationRequested)
            {
                ShowError(DescribeGitError(exception));
            }
        }
        catch (IOException)
        {
            if (!token.IsCancellationRequested)
            {
                ShowError("Could not read the file. Check that it exists on disk.");
            }
        }
        catch (UnauthorizedAccessException)
        {
            if (!token.IsCancellationRequested)
            {
                ShowError("Could not read the file. Check the file permissions.");
            }
        }
    }

    private async Task<BlameResult> AnnotateAsync(BlameTarget target, BlameContent content, BlameOptions options, CancellationToken token)
    {
        var run = new LoadRun(new BlameModel(content.LineCount));
        _run = run;
        Lines = content.Lines;
        Model = run.Model;
        StatusText = "Annotating... 0%";
        StateMessage = string.Empty;
        State = BlameState.Ready;
        if (target.Line is { } line)
        {
            SelectLine(line);
        }

        _ui.Observe(SuggestOptimizeWhenSlowAsync(run, token), "Blame speed hint");
        _batchTimer.Start();
        await Task.Run(() => PumpAsync(run, target, options, token), token);
        token.ThrowIfCancellationRequested();
        _batchTimer.Stop();
        DrainRun();
        run.IsFinished = true;
        ShowOptimizeHint = false;

        if (run.MaxEndLine > content.LineCount || run.Model.AnnotatedLineCount != content.LineCount)
        {
            return await AnnotateFromPorcelainAsync(target, options, token);
        }

        var result = new BlameResult(content.Lines, run.All);
        ShowSummary(run.Model);
        return result;
    }

    private async Task SuggestOptimizeWhenSlowAsync(LoadRun run, CancellationToken token)
    {
        try
        {
            await Task.Delay(SlowBlameDelay, token);
            if (_disposed || _run != run || run.IsFinished || token.IsCancellationRequested)
            {
                return;
            }

            var health = await new RepositoryHealthOps(_session.Runner).ReadAsync(_session.RepoPath, token);
            if (!_disposed && _run == run && !run.IsFinished && !token.IsCancellationRequested)
            {
                ShowOptimizeHint = !health.HasChangedPathFilters;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException)
        {
        }
    }

    private async Task<BlameResult> AnnotateFromPorcelainAsync(BlameTarget target, BlameOptions options, CancellationToken token)
    {
        StatusText = "Annotating... (slow mode)";
        var porcelain = await _operations.ReadPorcelainAsync(_session.RepoPath, target.Sha, target.Path, options, token);
        token.ThrowIfCancellationRequested();
        var model = new BlameModel(porcelain.Lines.Count);
        model.Apply(porcelain.Entries);
        _run = null;
        Lines = porcelain.Lines;
        Model = model;
        ShowSummary(model);
        if (target.Line is { } line)
        {
            SelectLine(line);
        }

        return new BlameResult(porcelain.Lines, porcelain.Entries);
    }

    private async Task PumpAsync(LoadRun run, BlameTarget target, BlameOptions options, CancellationToken token)
    {
        await foreach (var entry in _operations
            .StreamAsync(_session.RepoPath, target.Sha, target.Path, options, token)
            .ConfigureAwait(false))
        {
            lock (run.Gate)
            {
                run.Pending.Add(entry);
            }
        }
    }

    private void DrainRun()
    {
        if (_run is not { } run)
        {
            return;
        }

        List<BlameEntry> batch;
        lock (run.Gate)
        {
            if (run.Pending.Count == 0)
            {
                return;
            }

            batch = run.Pending;
            run.Pending = [];
        }

        foreach (var entry in batch)
        {
            run.MaxEndLine = Math.Max(run.MaxEndLine, entry.FinalLine + entry.LineCount - 1);
        }

        run.All.AddRange(batch);
        run.Model.Apply(batch);
        var percent = run.Model.LineCount == 0 ? 100 : run.Model.AnnotatedLineCount * 100 / run.Model.LineCount;
        StatusText = $"Annotating... {percent.ToString(CultureInfo.InvariantCulture)}%";
    }

    private void ShowResult(BlameTarget target, BlameResult result)
    {
        var model = new BlameModel(result.Lines.Count);
        model.Apply(result.Entries);
        Lines = result.Lines;
        Model = model;
        StateMessage = string.Empty;
        State = BlameState.Ready;
        ShowSummary(model);
        if (target.Line is { } line)
        {
            SelectLine(line);
        }
    }

    private void ShowSummary(BlameModel model)
    {
        var lines = model.LineCount.ToString("N0", CultureInfo.InvariantCulture);
        var commits = model.Commits.Count.ToString("N0", CultureInfo.InvariantCulture);
        StatusText = $"{lines} {(model.LineCount == 1 ? "line" : "lines")}, {commits} {(model.Commits.Count == 1 ? "commit" : "commits")}";
    }

    private void SelectLine(int line)
    {
        var count = Lines?.Count ?? 0;
        if (count == 0)
        {
            return;
        }

        var clamped = Math.Clamp(line, 1, count);
        CurrentLine = clamped;
        ScrollRequested?.Invoke(this, clamped);
    }

    private void ShowContentState(BlameContent content)
    {
        Lines = null;
        Model = null;
        StatusText = string.Empty;
        StateMessage = content.Kind switch
        {
            BlameContentKind.Binary => "Binary file. Blame is not available.",
            BlameContentKind.Empty => "The file is empty.",
            _ when content.LineCount > 0 =>
                $"The file is too large to annotate ({content.LineCount.ToString("N0", CultureInfo.InvariantCulture)} lines). Open it in the editor.",
            _ => "The file is too large to annotate. Open it in the editor.",
        };
        State = content.Kind switch
        {
            BlameContentKind.Binary => BlameState.Binary,
            BlameContentKind.Empty => BlameState.Empty,
            _ => BlameState.TooLarge,
        };
    }

    private void ShowError(string message)
    {
        _batchTimer.Stop();
        _run = null;
        Lines = null;
        Model = null;
        StatusText = string.Empty;
        StateMessage = message;
        State = BlameState.Error;
    }

    private string DescribeGitError(GitException exception)
    {
        var error = exception.StandardError;
        var markerIndex = error.IndexOf(MissingIgnoreRevsMarker, StringComparison.Ordinal);
        if (markerIndex < 0)
        {
            return "Could not annotate the file. Details are in the command log.";
        }

        var name = error[(markerIndex + MissingIgnoreRevsMarker.Length)..].TrimStart(':', ' ').Split('\n')[0].Trim();
        if (name.Length == 0 && _ignoreRevsFiles.Count > 0)
        {
            name = _ignoreRevsFiles[0];
        }

        var file = name.Length > 0 ? $"The file '{name}'" : "The file";
        return $"Could not annotate the file. {file} from the setting blame.ignoreRevsFile does not exist. Create the file or remove the setting.";
    }

    private async Task ReadIgnoreRevsFilesAsync(CancellationToken token)
    {
        var result = await _session.Runner.RunAsync(
            _session.RepoPath,
            ["config", "--get-all", "blame.ignoreRevsFile"],
            ConfigOptions,
            cancellationToken: token);
        var files = result.ExitCode == 0
            ? result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];
        if (!files.SequenceEqual(_ignoreRevsFiles, StringComparer.Ordinal))
        {
            _ignoreRevsFiles = files;
            OnPropertyChanged(nameof(HasIgnoreRevs));
            OnPropertyChanged(nameof(IgnoreRevsText));
        }
    }

    private void CancelMessageReads()
    {
        foreach (var cancellation in _messageCancellations)
        {
            try
            {
                cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        _messageCancellations.Clear();
        _messages.Clear();
        _messageRequests.Clear();
    }

    private async Task ReadMessageAsync(string sha, CancellationTokenSource cancellation)
    {
        try
        {
            var message = await _session.ReadBodyAsync(sha, cancellation.Token);
            _messages[sha] = message;
            CommitMessageLoaded?.Invoke(this, sha);
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException)
        {
            _messageRequests.Remove(sha);
        }
        finally
        {
            _messageCancellations.Remove(cancellation);
            cancellation.Dispose();
        }
    }

    private sealed class LoadRun(BlameModel model)
    {
        public object Gate { get; } = new();

        public BlameModel Model { get; } = model;

        public List<BlameEntry> Pending { get; set; } = [];

        public List<BlameEntry> All { get; } = [];

        public int MaxEndLine { get; set; }

        public bool IsFinished { get; set; }
    }
}
