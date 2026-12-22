namespace Woodpile.Git.Model;

/// <summary>One row of <c>git ls-tree -l</c>. <paramref name="Size"/> is <c>null</c> for a folder or a submodule.</summary>
public sealed record TreeEntry(string Mode, TreeEntryKind Kind, string Oid, long? Size, string Name);
