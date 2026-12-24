namespace Woodpile.App.Highlighting;

/// <summary>
/// Finds the syntax of one side of a file. It does not choose colors, see <see cref="ISyntaxTheme"/>.
/// Call it on a background thread: the first call loads the grammars.
/// </summary>
public interface ISyntaxHighlighter
{
    /// <summary>
    /// A larger file gets no color. The caller checks it before it reads a file. It can change at any time.
    /// </summary>
    int MaxFileBytes { get; set; }

    bool CanHighlight(string path);

    /// <summary>The language of the file name, or null. The same value means the same grammar.</summary>
    string? LanguageOf(string path);

    /// <param name="path">A file name or a path. Only it decides the language.</param>
    /// <param name="lines">All lines of the old or the new file, numbered as git numbers them.</param>
    /// <returns><see cref="HighlightedFile.Plain"/> for an unknown language, a too long file or a failure.</returns>
    HighlightedFile Highlight(string path, IReadOnlyList<string> lines, CancellationToken cancellationToken);
}
