namespace Woodpile.App.ViewModels;

public static class PullRequestBranchRule
{
    public static string ResolveBaseBranch(string? configured, IEnumerable<string> localBranchNames)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim();
        }

        var auto = new[] { "develop", "main", "master" }.FirstOrDefault(candidate =>
            localBranchNames.Contains(candidate, StringComparer.Ordinal));
        return auto ?? "main";
    }

    public static bool IsBaseBranch(string branch, string baseBranch) =>
        string.Equals(branch, baseBranch, StringComparison.Ordinal);

    public static string BaseBranchHint(string branch) =>
        $"\"{branch}\" is the base branch. Choose another branch for the pull request.";
}
