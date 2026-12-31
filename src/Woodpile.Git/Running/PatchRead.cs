namespace Woodpile.Git.Running;

/// <param name="EndsInLargeFile">The last file of the output is over the limit and has only its header.</param>
internal readonly record struct PatchRead(byte[] Output, bool EndsInLargeFile);
