namespace Woodpile.App.ViewModels;

/// <param name="Title">The path of the file in a preview of several files, else null.</param>
/// <param name="IsSingleVersion">A file shown on its own, not as a change.</param>
public sealed record ImageComparison(
    ImageSide? Before,
    ImageSide? After,
    string? Title = null,
    bool IsSingleVersion = false)
{
    public bool IsTooLarge => Before is { Content: null } || After is { Content: null };
}
