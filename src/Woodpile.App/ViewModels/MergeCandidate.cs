using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

/// <summary>A branch that the picker of the Merge button offers.</summary>
public sealed record MergeCandidate(string Label, string SourceRef)
{
    /// <returns>The local branches, then the remote branches, each sorted by name.</returns>
    public static IReadOnlyList<MergeCandidate> From(IReadOnlyList<RefInfo> refs, string currentBranch)
    {
        var local = refs
            .Where(reference => reference.Kind == RefKind.LocalBranch
                && !reference.IsCurrent
                && !string.Equals(reference.Name, currentBranch, StringComparison.Ordinal))
            .OrderBy(reference => reference.Name, StringComparer.OrdinalIgnoreCase)
            .Select(reference => new MergeCandidate(reference.Name, reference.Name));
        var remote = refs
            .Where(reference => reference.Kind == RefKind.RemoteBranch
                && !reference.Name.EndsWith("/HEAD", StringComparison.Ordinal))
            .OrderBy(reference => reference.Name, StringComparer.OrdinalIgnoreCase)
            .Select(reference => new MergeCandidate($"Remote: {reference.Name}", reference.Name));
        return [.. local, .. remote];
    }
}
