namespace Woodpile.Core.Model;

public sealed record HistoryScope(bool All, IReadOnlyList<string> Revisions)
{
    public static HistoryScope AllBranches { get; } = new(true, []);

    public static HistoryScope ForRevisions(params string[] revisions) => new(false, revisions);
}
