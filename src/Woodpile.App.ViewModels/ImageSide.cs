namespace Woodpile.App.ViewModels;

/// <summary>One version of an image. <paramref name="Content"/> is null when the file is too large to read.</summary>
public sealed record ImageSide(byte[]? Content, long Size)
{
    // A reload with the same bytes must keep the shown picture.
    public bool Equals(ImageSide? other) =>
        other is not null && Size == other.Size && Content.AsSpan().SequenceEqual(other.Content);

    public override int GetHashCode() => Size.GetHashCode();
}
