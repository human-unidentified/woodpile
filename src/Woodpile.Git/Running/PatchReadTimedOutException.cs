namespace Woodpile.Git.Running;

internal sealed class PatchReadTimedOutException : Exception
{
    public PatchReadTimedOutException()
        : base("Diff timed out")
    {
    }
}
