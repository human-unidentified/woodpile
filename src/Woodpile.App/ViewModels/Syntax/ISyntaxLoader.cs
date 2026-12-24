namespace Woodpile.App.ViewModels.Syntax;

public interface ISyntaxLoader
{
    /// <summary>The largest file that gets colors.</summary>
    int MaxFileBytes { get; set; }

    /// <summary>The themes that the colors are drawn with. A change needs no new load.</summary>
    SyntaxColorScheme Scheme { get; }

    /// <summary>Drops the colors that it keeps for later.</summary>
    void ClearCache();

    /// <summary>Reads and parses both sides of a file. Call it on a background thread.</summary>
    /// <param name="oldLines">The last line number of the old side that the diff shows.</param>
    /// <param name="newLines">The last line number of the new side that the diff shows.</param>
    /// <param name="onLargeFile">Runs as soon as a file is known to be so large that its colors take long.</param>
    Task<SyntaxFileColors> LoadAsync(
        SyntaxRepository repository,
        SyntaxFileSource source,
        int oldLines,
        int newLines,
        Action? onLargeFile = null,
        CancellationToken cancellationToken = default);
}
