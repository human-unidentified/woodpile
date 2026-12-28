namespace Woodpile.App.ViewModels;

internal static class RepoFileFilter
{
    public const int ResultLimit = 500;

    public sealed record Result(IReadOnlyList<RepoFileMatch> Matches, int TotalMatches, bool Truncated);

    public static Result Match(IReadOnlyList<string> paths, string query, CancellationToken cancellationToken = default)
    {
        var matches = new List<RepoFileMatch>(Math.Min(paths.Count, ResultLimit));
        var total = 0;
        for (var index = 0; index < paths.Count; index++)
        {
            if ((index & 255) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            var path = paths[index];
            if (!path.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            total++;
            if (matches.Count < ResultLimit)
            {
                matches.Add(new RepoFileMatch(path));
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new Result(matches, total, total > ResultLimit);
    }
}
