namespace Woodpile.Git.Ops;

/// <summary>One answer of <see cref="BlobReader"/>.</summary>
public readonly record struct Blob(byte[]? Content, bool IsTooLarge);
