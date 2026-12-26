using Woodpile.App.Highlighting;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Syntax;

/// <summary>The colors of one shown diff. The diff view says which files are on screen. UI thread only.</summary>
public sealed class DiffSyntax
{
    // At least one screen of rows. A file below it gets its colors when a view shows it.
    private const int FirstScreenRows = 80;

    private readonly SyntaxService _service;
    private readonly IReadOnlyList<DiffLine> _lines;
    private readonly IReadOnlyList<SyntaxFileSource?> _files;
    private readonly SyntaxFileColors?[] _colors;
    private readonly bool[] _done;
    private (int Old, int New)[]? _lastLines;
    private TaskCompletionSource? _firstScreen;
    private long _bytes;
    private int _revision;
    private int _first;
    private int _last = -1;

    internal DiffSyntax(
        SyntaxService service,
        SyntaxRepository repository,
        IReadOnlyList<DiffLine> lines,
        IReadOnlyList<SyntaxFileSource?> files)
    {
        _service = service;
        Repository = repository;
        _lines = lines;
        _files = files;
        _colors = new SyntaxFileColors?[files.Count];
        _done = files.Select(file => file is null).ToArray();
        _revision = service.Revision;
    }

    public SyntaxRepository Repository { get; }

    /// <summary>A file got its colors.</summary>
    public event Action? Changed;

    /// <summary>A view listens for new colors.</summary>
    internal bool HasViewer => Changed is not null;

    /// <summary>A setting changed what the diff must draw. A view unsubscribes when it leaves the screen.</summary>
    public event Action? SettingsChanged
    {
        add => _service.SettingsChanged += value;
        remove => _service.SettingsChanged -= value;
    }

    /// <summary>Null when the theme does not load.</summary>
    public ISyntaxTheme? Theme(bool isDark) => _service.Scheme.Theme(isDark);

    /// <param name="first">The index of the first file on screen.</param>
    /// <param name="last">The index of the last file on screen.</param>
    public void Show(int first, int last)
    {
        _first = Math.Max(0, first);
        _last = Math.Min(_files.Count - 1, last);
        DropOldColors();
        if (_service.IsEnabled && NextFile() >= 0)
        {
            _service.Request(this);
        }
    }

    /// <summary>Asks for the colors of the first screen, before a view has the diff.</summary>
    /// <returns>A task that ends when these colors are loaded.</returns>
    internal Task LoadFirstScreen()
    {
        var headers = 0;
        for (var i = 0; i < Math.Min(_lines.Count, FirstScreenRows); i++)
        {
            if (_lines[i].Kind == DiffLineKind.FileHeader)
            {
                headers++;
            }
        }

        var loaded = _firstScreen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Show(0, Math.Max(0, headers - 1));
        if (!_service.IsEnabled || NextFile() < 0)
        {
            loaded.TrySetResult();
        }

        return loaded.Task;
    }

    /// <summary>A diff that waits for its first screen shows now. Any thread can call it.</summary>
    internal void EndWait() => _firstScreen?.TrySetResult();

    /// <summary>The diff is not on screen any more.</summary>
    public void Hide() => _service.Cancel(this);

    public SyntaxFileColors? ColorsOf(int file)
    {
        DropOldColors();
        return (uint)file < (uint)_colors.Length ? _colors[file] : null;
    }

    internal Work? NextWork()
    {
        var file = NextFile();
        if (file < 0)
        {
            return null;
        }

        _lastLines ??= LastLines();
        return new Work(file, _files[file]!, _lastLines[file].Old, _lastLines[file].New);
    }

    internal void Set(int file, SyntaxFileColors? colors)
    {
        _done[file] = true;
        _colors[file] = colors;
        _bytes += SizeOf(colors);
        DropFarFiles();
        if (colors is { Old: not null } or { New: not null })
        {
            Changed?.Invoke();
        }
    }

    // Colors of another size limit, or from before the colors were turned off.
    private void DropOldColors()
    {
        if (_revision == _service.Revision)
        {
            return;
        }

        _revision = _service.Revision;
        _bytes = 0;
        for (var file = 0; file < _colors.Length; file++)
        {
            _colors[file] = null;
            _done[file] = _files[file] is null;
        }
    }

    // A diff of many large files must not keep the colors of all of them. A dropped file loads again when
    // it comes on screen. A file on screen is never dropped, so the limit can't cause a load and drop loop.
    private void DropFarFiles()
    {
        while (_bytes > _service.MaxBytesPerDiff)
        {
            var farthest = -1;
            var distance = 0;
            for (var file = 0; file < _colors.Length; file++)
            {
                var away = Math.Max(_first - file, file - _last);
                if (away > distance && SizeOf(_colors[file]) > 0)
                {
                    (farthest, distance) = (file, away);
                }
            }

            if (farthest < 0)
            {
                return;
            }

            _bytes -= SizeOf(_colors[farthest]);
            _colors[farthest] = null;
            _done[farthest] = false;
        }
    }

    private static long SizeOf(SyntaxFileColors? colors) =>
        (colors?.Old?.EstimatedBytes ?? 0) + (colors?.New?.EstimatedBytes ?? 0);

    private int NextFile()
    {
        for (var file = _first; file <= _last; file++)
        {
            if (!_done[file])
            {
                return file;
            }
        }

        return -1;
    }

    private (int Old, int New)[] LastLines()
    {
        var last = new (int Old, int New)[_files.Count];
        var headers = 0;
        foreach (var line in _lines)
        {
            if (line.Kind == DiffLineKind.FileHeader)
            {
                headers++;
                continue;
            }

            var file = Math.Max(0, headers - 1);
            if (file < last.Length)
            {
                last[file] = (Math.Max(last[file].Old, line.OldNo ?? 0), Math.Max(last[file].New, line.NewNo ?? 0));
            }
        }

        return last;
    }

    internal sealed record Work(int File, SyntaxFileSource Source, int OldLines, int NewLines);
}
