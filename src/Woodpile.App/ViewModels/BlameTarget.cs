namespace Woodpile.App.ViewModels;

/// <summary>What to annotate. <see cref="Sha"/> is null for the file on disk. <see cref="Line"/> is 1-based.</summary>
public sealed record BlameTarget(string Path, string? Sha = null, int? Line = null);
