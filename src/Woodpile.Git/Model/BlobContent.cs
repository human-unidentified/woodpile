namespace Woodpile.Git.Model;

/// <summary>
/// A file at one revision. <paramref name="Text"/> is filled for <see cref="BlobContentKind.Text"/>
/// and <see cref="BlobContentKind.LfsPointer"/>. <paramref name="Size"/> is the size in bytes.
/// </summary>
public sealed record BlobContent(BlobContentKind Kind, string Text, long Size);
