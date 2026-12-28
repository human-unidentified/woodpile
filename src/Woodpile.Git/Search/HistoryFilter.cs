namespace Woodpile.Git.Search;

/// <summary>Filters loaded history by exact author names and local author-date days.</summary>
public sealed record HistoryFilter(IReadOnlyList<string> Authors, DateOnly? From, DateOnly? To)
{
    public static HistoryFilter Empty { get; } = new([], null, null);

    public bool IsEmpty => Authors.Count == 0 && From is null && To is null;
}
