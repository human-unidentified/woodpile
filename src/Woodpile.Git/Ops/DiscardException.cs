namespace Woodpile.Git.Ops;

/// <summary>A discard that failed after its checks. The message says what is done and what is not.</summary>
public sealed class DiscardException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>Nothing failed: the discard left out files that changed while it ran.</summary>
    public bool OnlySkippedFiles { get; init; }
}
