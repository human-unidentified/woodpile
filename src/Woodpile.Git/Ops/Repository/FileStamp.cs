namespace Woodpile.Git.Ops;

/// <summary>Enough of a file on disk to see that it changed.</summary>
public readonly record struct FileStamp(long Length, DateTime WrittenUtc);
