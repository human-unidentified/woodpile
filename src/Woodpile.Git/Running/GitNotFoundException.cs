namespace Woodpile.Git.Running;

public sealed class GitNotFoundException : Exception
{
    public GitNotFoundException(string message)
        : base(message)
    {
    }

    public GitNotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
