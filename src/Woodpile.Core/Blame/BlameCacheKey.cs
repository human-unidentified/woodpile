namespace Woodpile.Core.Blame;

public readonly record struct BlameCacheKey(string Sha, string Path, bool IgnoreWhitespace, bool DetectMovedLines, bool IgnoreRevs);
