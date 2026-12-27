namespace Woodpile.Git.Running;

internal sealed class PatchReadLimitException : Exception
{
    public PatchReadLimitException()
        : base("Diff input limit exceeded")
    {
    }
}
