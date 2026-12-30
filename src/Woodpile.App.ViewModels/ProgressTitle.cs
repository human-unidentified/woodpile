namespace Woodpile.App.ViewModels;

public sealed record ProgressTitle(string Running, string Failed)
{
    public static ProgressTitle Push { get; } = new("Pushing", "Push failed");

    public static ProgressTitle Pull { get; } = new("Pulling", "Pull failed");

    public static ProgressTitle Fetch { get; } = new("Fetching", "Fetch failed");

    public static ProgressTitle Commit { get; } = new("Committing", "Commit failed");

    public static ProgressTitle For(string running) =>
        new(running, running.EndsWith(" failed", StringComparison.OrdinalIgnoreCase) ? running : $"{running} failed");

    public string Cancelled => Failed.EndsWith(" failed", StringComparison.Ordinal)
        ? Failed[..^" failed".Length] + " cancelled"
        : Failed;
}
