namespace Woodpile.Git.Model;

public enum SnapshotKind
{
    Manual,
    Auto,

    /// <summary>Made before a restore replaces files.</summary>
    Safety,
}
