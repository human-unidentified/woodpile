using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public static class PullRequestBranchRule
{
    public static string ResolveBaseBranch(string? configured, IReadOnlyList<RefInfo> refs)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim();
        }

        var auto = new[] { "develop", "main", "master" }.FirstOrDefault(candidate =>
            refs.Any(reference => reference.Kind == RefKind.LocalBranch
                && string.Equals(reference.Name, candidate, StringComparison.Ordinal)));
        return auto ?? "main";
    }

    public static bool IsBaseBranch(string branch, string baseBranch) =>
        string.Equals(branch, baseBranch, StringComparison.Ordinal);

    public static string BaseBranchHint(string branch) =>
        $"\"{branch}\" is the base branch. Choose another branch for the pull request.";
}
