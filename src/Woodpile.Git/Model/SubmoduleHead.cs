namespace Woodpile.Git.Model;

/// <summary>The commit at HEAD of a submodule. The path of a nested submodule starts with the path of its parent.</summary>
public sealed record SubmoduleHead(string Path, string Sha);
