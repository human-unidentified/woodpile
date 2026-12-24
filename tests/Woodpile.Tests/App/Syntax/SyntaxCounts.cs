using Woodpile.App.Highlighting;
using Woodpile.App.Highlighting.TextMate;
using Woodpile.App.ViewModels.Syntax;

namespace Woodpile.Tests.App.Syntax;

/// <summary>The real highlighter and themes, which count their work. The window tests use it too.</summary>
internal sealed class SyntaxCounts : ISyntaxHighlighter, ISyntaxThemes, ISyntaxLoader
{
    // A slow machine must not cut a parse: a cut result is not cached.
    private readonly TextMateHighlighter _highlighter = new(
        _ => { }, new SyntaxLimits { LineTime = TimeSpan.FromHours(1), FileTime = TimeSpan.FromHours(1) });
    private readonly TextMateThemes _themes = new(_ => { });
    private readonly SyntaxLoader _loader;
    private int _parses;
    private int _colorMappings;
    private int _mappingsPerParse;
    private int _loads;

    public SyntaxCounts(int maxFileBytes = SyntaxLimits.DefaultMaxFileBytes)
    {
        _highlighter.MaxFileBytes = maxFileBytes;
        _loader = new SyntaxLoader(this, this, new SyntaxCache());
    }

    public int MaxFileBytes
    {
        get => _highlighter.MaxFileBytes;
        set => _highlighter.MaxFileBytes = value;
    }

    int ISyntaxLoader.MaxFileBytes
    {
        get => _loader.MaxFileBytes;
        set => _loader.MaxFileBytes = value;
    }

    public SyntaxColorScheme Scheme => _loader.Scheme;

    public void ClearCache() => _loader.ClearCache();

    public int Parses => _parses;

    /// <summary>Asks of a theme for the color of one scope.</summary>
    public int ColorMappings => _colorMappings;

    /// <summary>What one color mapping for each parse and each of the two themes costs.</summary>
    public int ExpectedColorMappings => _mappingsPerParse;

    /// <summary>Requests that reached the loader.</summary>
    public int Loads => _loads;

    public bool CanHighlight(string path) => _highlighter.CanHighlight(path);

    public string? LanguageOf(string path) => _highlighter.LanguageOf(path);

    public HighlightedFile Highlight(string path, IReadOnlyList<string> lines, CancellationToken cancellationToken)
    {
        var file = _highlighter.Highlight(path, lines, cancellationToken);
        Interlocked.Increment(ref _parses);
        Interlocked.Add(ref _mappingsPerParse, 2 * file.Scopes.Count);
        return file;
    }

    public IReadOnlyList<string> Names => _themes.Names;

    public ISyntaxTheme? Load(string name) =>
        _themes.Load(name) is { } theme ? new CountingTheme(this, theme) : null;

    public Task<SyntaxFileColors> LoadAsync(
        SyntaxRepository repository,
        SyntaxFileSource source,
        int oldLines,
        int newLines,
        Action? onLargeFile = null,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _loads);
        return _loader.LoadAsync(repository, source, oldLines, newLines, onLargeFile, cancellationToken);
    }

    private sealed class CountingTheme(SyntaxCounts counts, ISyntaxTheme theme) : ISyntaxTheme
    {
        public SyntaxColor? ColorOf(IReadOnlyList<string> scopes)
        {
            Interlocked.Increment(ref counts._colorMappings);
            return theme.ColorOf(scopes);
        }
    }
}
