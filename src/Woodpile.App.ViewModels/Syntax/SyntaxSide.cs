namespace Woodpile.App.ViewModels.Syntax;

/// <summary>Where the text of one side of a file comes from: a blob or a file on disk.</summary>
/// <param name="Path">The path in the repository. It decides the language.</param>
public sealed record SyntaxSide(string Path, string? BlobId, string? DiskPath);
