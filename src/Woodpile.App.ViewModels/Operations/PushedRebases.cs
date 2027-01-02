using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

/// <summary>Remembers the branches whose pushed commits an interactive rebase changed, until the app closes.</summary>
public sealed class PushedRebases
{
    private readonly Dictionary<string, (string Branch, string Head)> _before = new(StringComparer.Ordinal);

    public void Add(RepoTabViewModel tab, RewriteBackup backup) => _before[tab.RepoPath] = (backup.Branch, backup.Sha);

    /// <summary>
    /// True when a push must replace the commits that the rebase changed. False when the remote also has
    /// commits that the branch never had, because a force push would remove them.
    /// </summary>
    public async Task<bool> NeedsForcePushAsync(RepoTabViewModel tab, string localBranch)
    {
        if (!_before.TryGetValue(tab.RepoPath, out var before)
            || before.Branch != localBranch
            || localBranch != tab.BranchName
            || !tab.HasBehind)
        {
            return false;
        }

        try
        {
            var unknown = await tab.Session.Runner.RunAsync(
                tab.RepoPath,
                ["rev-list", "--max-count=1", "@{upstream}", "--not", "HEAD", before.Head, "--"],
                new GitOptions { BackgroundRead = true });
            return string.IsNullOrWhiteSpace(unknown.StandardOutput);
        }
        catch (GitException)
        {
            // The user can still turn the option on.
            return false;
        }
    }
}
