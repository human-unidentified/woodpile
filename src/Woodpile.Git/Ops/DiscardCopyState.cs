namespace Woodpile.Git.Ops;

/// <summary>A discard copy compared with the file that is at its path now.</summary>
public enum DiscardCopyState
{
    Unknown,
    Missing,
    Same,
    Different,
}
