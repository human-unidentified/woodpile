using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Syntax;

/// <summary>
/// Loads the colors of the diffs on screen, one file at a time on a background thread. The newest diff
/// goes first: it cancels older work, which starts again while its diff is still on screen. Call it on
/// the UI thread.
/// </summary>
public sealed class SyntaxService(
    IUiDispatcher ui,
    ISyntaxLoader loader,
    Action<string> warn,
    long maxBytesPerDiff = SyntaxService.DefaultMaxBytesPerDiff)
{
    public const long DefaultMaxBytesPerDiff = 64 * 1024 * 1024;

    /// <summary>
    /// A diff must stay on screen this long before its work starts. It is longer than the key repeat,
    /// so a held arrow key starts nothing.
    /// </summary>
    public static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(150);

    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    // The diffs on screen that wait for colors, the newest last. The running work is for the newest one.
    private readonly List<DiffSyntax> _wanted = [];
    private IUiTimer? _timer;
    private CancellationTokenSource? _running;

    /// <summary>False: no diff gets colors, and no file is read for them.</summary>
    public bool IsEnabled { get; private set; } = true;

    /// <summary>It grows when the colors that the diffs hold are out of date.</summary>
    internal int Revision { get; private set; }

    /// <summary>A setting changed what the diffs on screen must draw.</summary>
    public event Action? SettingsChanged;

    internal SyntaxColorScheme Scheme => loader.Scheme;

    /// <summary>
    /// Takes over the settings at once. A new theme only draws again. A new size limit or on/off also drops
    /// the colors of the diffs, and the diffs on screen ask again.
    /// </summary>
    public void Use(SyntaxPreferences preferences)
    {
        var reload = preferences.Enabled != IsEnabled || preferences.MaxFileBytes != MaxFileBytes;
        if (reload)
        {
            Stop();
            _wanted.Clear();
            IsEnabled = preferences.Enabled;
            MaxFileBytes = preferences.MaxFileBytes;
            Revision++;
        }

        if (loader.Scheme.Use(preferences.LightTheme, preferences.DarkTheme) || reload)
        {
            SettingsChanged?.Invoke();
        }
    }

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

    internal void Request(DiffSyntax diff)
    {
        _timer ??= ui.CreateTimer(Delay, Start);
        if (!_wanted.Contains(diff))
        {
            Stop();
            _wanted.Add(diff);
        }
        else if (_running is not null || _timer.IsEnabled)
        {
            return;
        }

        _timer.Start();
    }

    internal void Cancel(DiffSyntax diff)
    {
        var newest = _wanted.Count > 0 && ReferenceEquals(_wanted[^1], diff);
        if (_wanted.Remove(diff) && newest)
        {
            Stop();
            if (_wanted.Count > 0)
            {
                _timer!.Start();
            }
        }
    }

    private void Stop()
    {
        _timer?.Stop();

        // Cancel kills a git process. That must not happen on the UI thread.
        _ = _running?.CancelAsync();
        _running = null;
    }

    private void Start()
    {
        _timer!.Stop();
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
                    var colors = await Task.Run(() => LoadAsync(diff.Repository, next, token), token);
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

            // Another view waits already longer than the delay.
            if (_wanted.Count > 0)
            {
                Start();
            }
        }

        return next;
    }

    private async Task<SyntaxFileColors?> LoadAsync(SyntaxRepository repository, DiffSyntax.Work work, CancellationToken token)
    {
        try
        {
            return await loader.LoadAsync(repository, work.Source, work.OldLines, work.NewLines, token);
        }
        catch (Exception exception) when (!token.IsCancellationRequested)
        {
            // Colors are an extra. A failure leaves the diff plain and shows no dialog.
            warn($"No syntax colors: {exception.GetType().Name}: {exception.Message}".ReplaceLineEndings(" "));
            return null;
        }
    }
}
