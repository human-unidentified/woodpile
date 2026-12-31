using System.Diagnostics.CodeAnalysis;
using Woodpile.App.Highlighting;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Syntax;

/// <summary>
/// Loads the colors of the diffs on screen and of the diff that comes next, one file at a time on a
/// background thread. The newest diff goes first: it cancels older work, which starts again while its
/// diff is still wanted. Call it on the UI thread.
/// </summary>
[SuppressMessage("Design", "CA1001", Justification = "It lives as long as the app, and a load that still runs releases the semaphore at its end.")]
public sealed class SyntaxService(
    IUiDispatcher ui,
    ISyntaxLoader loader,
    Action<string> warn,
    long maxBytesPerDiff = SyntaxService.DefaultMaxBytesPerDiff)
{
    public const long DefaultMaxBytesPerDiff = 64 * 1024 * 1024;

    /// <summary>
    /// The work starts at once, but not for a diff that comes this soon after another one. That one waits
    /// until the changes stop. It is longer than the key repeat, so a held arrow key starts nothing.
    /// </summary>
    public static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(150);

    /// <summary>The longest time from a click that the old diff stays, and that a new one waits for colors.</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromMilliseconds(200);

    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    // The diffs that wait for colors, the newest last. The running work is for the newest one.
    private readonly List<DiffSyntax> _wanted = [];
    private readonly HashSet<CancellationTokenSource> _fileLoads = [];
    private IUiTimer? _pause;
    private CancellationTokenSource? _running;

    /// <summary>False: no diff gets colors, and no file is read for them.</summary>
    public bool IsEnabled { get; private set; } = true;

    /// <summary>It grows when the colors that the diffs hold are out of date.</summary>
    internal int Revision { get; private set; }

    /// <summary>A setting changed what the diffs on screen must draw.</summary>
    public event Action? SettingsChanged;

    internal SyntaxColorScheme Scheme => loader.Scheme;

    /// <summary>The theme of one look of the app. Null when it does not load.</summary>
    public ISyntaxTheme? Theme(bool isDark) => Scheme.Theme(isDark);

    /// <summary>
    /// Takes over the settings at once. A new theme only draws again. A new size limit or on/off also drops
    /// the colors of the diffs, and the diffs on screen ask again.
    /// </summary>
    public void Use(SyntaxPreferences preferences)
    {
        var reload = preferences.Enabled != IsEnabled || preferences.MaxFileBytes != MaxFileBytes;
        if (reload)
        {
            _pause?.Stop();
            CancelRunning();
            CancelFileLoads();

            // A diff that waits for these colors shows now.
            _wanted.ForEach(diff => diff.EndWait());
            _wanted.Clear();
            IsEnabled = preferences.Enabled;
            MaxFileBytes = preferences.MaxFileBytes;
            Revision++;
            if (!IsEnabled)
            {
                ui.Observe(ClearCacheAsync(), "Syntax colors");
            }
        }

        if (loader.Scheme.Use(preferences.LightTheme, preferences.DarkTheme) || reload)
        {
            SettingsChanged?.Invoke();
        }
    }

    private async Task ClearCacheAsync()
    {
        // A cancelled run can still add its result. Clear after it ends.
        await _oneAtATime.WaitAsync();
        try
        {
            loader.ClearCache();
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    /// <summary>It runs for <see cref="Delay"/> after a new diff. For tests.</summary>
    internal IUiTimer? Pause => _pause;

    /// <summary>The memory for the colors that one open diff keeps.</summary>
    internal long MaxBytesPerDiff => maxBytesPerDiff;

    /// <summary>No diff waits for colors.</summary>
    internal bool IsIdle => _wanted.Count == 0;

    /// <summary>The largest file that gets colors. A diff that loads its colors later uses a new value.</summary>
    public int MaxFileBytes
    {
        get => loader.MaxFileBytes;
        set => loader.MaxFileBytes = value;
    }

    /// <param name="files">The files of the diff, in the order of their headers. A diff of one file has no header.</param>
    /// <returns>The same lines, with the information that the diff view needs for colors.</returns>
    public IReadOnlyList<DiffLine> Attach(
        SyntaxRepository repository,
        IReadOnlyList<DiffLine> lines,
        IReadOnlyList<SyntaxFileSource?> files) =>
        files.Any(file => file is not null)
            ? new SyntaxDiffLines(lines, new DiffSyntax(this, repository, lines, files))
            : lines;

    // The lines come with their colors when these are ready before the deadline. A diff that nobody sees
    // does not wait: it asks for no colors until a view shows it.
    public async Task<IReadOnlyList<DiffLine>> ColorAsync(
        SyntaxRepository repository,
        bool onScreen,
        Task deadline,
        IReadOnlyList<DiffLine> lines,
        IReadOnlyList<SyntaxFileSource?> files,
        CancellationToken token)
    {
        var colored = Attach(repository, lines, files);
        if (onScreen)
        {
            await WaitForColorsAsync(colored, deadline, token);
        }

        token.ThrowIfCancellationRequested();
        return colored;
    }

    /// <summary>
    /// Loads the colors of a diff before a view has it, so that the view can show it with its colors. It
    /// ends when the colors of the first screen are loaded, or when <paramref name="deadline"/> ends. The
    /// load then goes on. It ends at once when no colors can come, when a file is too large to be fast, and
    /// for a diff that comes soon after another one.
    /// </summary>
    public async Task WaitForColorsAsync(
        IReadOnlyList<DiffLine> lines,
        Task deadline,
        CancellationToken cancellationToken)
    {
        // A diff that comes soon gets its colors only after the pause.
        if (deadline.IsCompleted || _pause is { IsEnabled: true } || lines is not SyntaxDiffLines { Syntax: var diff })
        {
            return;
        }

        var loaded = diff.LoadFirstScreen();
        if (loaded.IsCompleted)
        {
            return;
        }

        try
        {
            await Task.WhenAny(loaded, deadline).WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // No view gets this diff.
            diff.Hide();
            throw;
        }
    }

    internal void Request(DiffSyntax diff)
    {
        _pause ??= ui.CreateTimer(Delay, PauseEnds);
        if (_wanted.Contains(diff))
        {
            // Each render asks again.
            if (_running is null && !_pause.IsEnabled)
            {
                _pause.Start();
            }

            return;
        }

        var soon = _pause.IsEnabled;
        CancelRunning();
        _wanted.Add(diff);
        RestartPause();
        if (!soon)
        {
            Start();
        }
    }

    internal void Cancel(DiffSyntax diff)
    {
        var newest = _wanted.Count > 0 && ReferenceEquals(_wanted[^1], diff);
        if (_wanted.Remove(diff) && newest)
        {
            CancelRunning();
            if (_wanted.Count > 0)
            {
                RestartPause();
            }
        }
    }

    private void CancelRunning()
    {
        // Cancel kills a git process. That must not happen on the UI thread.
        _ = _running?.CancelAsync();
        _running = null;
    }

    private void CancelFileLoads()
    {
        CancellationTokenSource[] sources;
        lock (_fileLoads)
        {
            sources = [.. _fileLoads];
        }

        foreach (var source in sources)
        {
            try
            {
                _ = source.CancelAsync();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    /// <summary>
    /// Loads the colors of one file by its blob id. The view shows the text first and calls this after it.
    /// The work is in the same one-at-a-time queue as the diffs, and a setting change cancels it.
    /// </summary>
    public async Task<SyntaxSideColors?> LoadBlobAsync(
        SyntaxRepository repository,
        string path,
        string oid,
        int lines,
        CancellationToken cancellationToken = default)
    {
        if (!IsEnabled || lines <= 0 || string.IsNullOrEmpty(path) || string.IsNullOrEmpty(oid))
        {
            return null;
        }

        var revision = Revision;
        var run = new CancellationTokenSource();
        lock (_fileLoads)
        {
            _fileLoads.Add(run);
        }

        using var callerRegistration = cancellationToken.Register(static state =>
        {
            try
            {
                _ = ((CancellationTokenSource)state!).CancelAsync();
            }
            catch (ObjectDisposedException)
            {
            }
        }, run);
        var token = run.Token;
        var acquired = false;
        var handedOff = false;
        Task<SyntaxSideColors?>? work = null;
        try
        {
            await _oneAtATime.WaitAsync(token);
            acquired = true;
            if (!IsEnabled || revision != Revision || token.IsCancellationRequested)
            {
                return null;
            }

            var source = new SyntaxFileSource(Old: null, new SyntaxSide(path, oid, DiskPath: null));
            work = Task.Run(async () => (await loader.LoadAsync(repository, source, 0, lines, null, token)).New);
            var colors = await work.WaitAsync(token);
            token.ThrowIfCancellationRequested();
            return IsEnabled && revision == Revision ? colors : null;
        }
        catch (OperationCanceledException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            return null;
        }
        catch (Exception exception)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (token.IsCancellationRequested)
            {
                return null;
            }

            warn($"No syntax colors: {exception.GetType().Name}: {exception.Message}".ReplaceLineEndings(" "));
            return null;
        }
        finally
        {
            lock (_fileLoads)
            {
                _fileLoads.Remove(run);
            }

            if (acquired && work is { IsCompleted: false })
            {
                handedOff = true;
                _ = ReleaseWhenDoneAsync(work, run);
            }
            else if (acquired)
            {
                _oneAtATime.Release();
            }

            if (!handedOff)
            {
                run.Dispose();
            }
        }
    }

    private async Task ReleaseWhenDoneAsync(Task work, CancellationTokenSource run)
    {
        // The caller stopped waiting, but the worker must finish before the next load starts.
        try
        {
            await work;
        }
        catch (Exception)
        {
        }
        finally
        {
            _oneAtATime.Release();
            run.Dispose();
        }
    }

    private void RestartPause()
    {
        _pause!.Stop();
        _pause.Start();
    }

    private void PauseEnds()
    {
        _pause!.Stop();
        if (_running is null)
        {
            Start();
        }
    }

    private void Start()
    {
        if (_wanted.Count > 0)
        {
            _running = new CancellationTokenSource();
            ui.Observe(RunAsync(_wanted[^1], _running), "Syntax colors");
        }
    }

    private async Task RunAsync(DiffSyntax diff, CancellationTokenSource running)
    {
        var token = running.Token;
        try
        {
            // A cancelled run can still be in a parse. The next one waits for it.
            await _oneAtATime.WaitAsync(token);
            try
            {
                while (await ui.InvokeAsync(() => NextFile(diff, running)) is { } next)
                {
                    var colors = await Task.Run(() => LoadAsync(diff, next, token), token);
                    await ui.InvokeAsync(() =>
                    {
                        if (!token.IsCancellationRequested)
                        {
                            diff.Set(next.File, colors);
                        }
                    });
                }
            }
            finally
            {
                _oneAtATime.Release();
            }
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            // A cancel kills git, so the old work can fail in any way. Nobody waits for it any more.
        }
    }

    private DiffSyntax.Work? NextFile(DiffSyntax diff, CancellationTokenSource running)
    {
        if (running.IsCancellationRequested)
        {
            return null;
        }

        var next = diff.NextWork();

        // In the same UI step, so a file that becomes visible now starts a new run.
        if (next is null)
        {
            _running = null;
            _wanted.Remove(diff);
            diff.EndWait();

            // Not at once: the diff that now has its colors can be about to replace an older one.
            if (_wanted.Count > 0)
            {
                RestartPause();
            }
        }

        return next;
    }

    private async Task<SyntaxFileColors?> LoadAsync(DiffSyntax diff, DiffSyntax.Work work, CancellationToken token)
    {
        try
        {
            return await loader.LoadAsync(
                diff.Repository, work.Source, work.OldLines, work.NewLines, diff.EndWait, token);
        }
        catch (Exception exception) when (!token.IsCancellationRequested)
        {
            // Colors are an extra. A failure leaves the diff plain and shows no dialog.
            warn($"No syntax colors: {exception.GetType().Name}: {exception.Message}".ReplaceLineEndings(" "));
            return null;
        }
    }
}
