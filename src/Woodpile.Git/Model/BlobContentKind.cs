namespace Woodpile.Git.Model;

public enum BlobContentKind
{
    Text,
    Empty,
    Binary,
    TooLarge,
    LfsPointer,
}
