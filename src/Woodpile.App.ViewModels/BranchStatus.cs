using Woodpile.Platform.Text;

namespace Woodpile.App.ViewModels;

/// <summary>The current branch as the status bar shows it.</summary>
public sealed record BranchStatus(string Label, string Tooltip, string AccessibleName)
{
    public static BranchStatus Create(string? branch, string headSha, string upstream, int ahead, int behind)
    {
        if (branch is null)
        {
            var sha = ShaText.ShortSha(headSha);
            var text = sha.Length > 0 ? $"Detached HEAD at {sha}" : "Detached HEAD";
            return new BranchStatus(
                sha.Length > 0 ? sha : "detached HEAD",
                text + ". No branch is checked out.",
                text);
        }

        var lines = new List<string>
        {
            branch,
            upstream.Length > 0 ? $"Upstream: {upstream}" : "No upstream branch",
        };
        var counts = new List<string>(2);
        if (ahead > 0)
        {
            counts.Add(Commits(ahead) + " to push");
        }

        if (behind > 0)
        {
            counts.Add(Commits(behind) + " to pull");
        }

        if (counts.Count > 0)
        {
            lines.Add(string.Join(", ", counts));
        }

        return new BranchStatus(
            branch,
            string.Join('\n', lines),
            string.Join(", ", counts.Prepend($"Current branch {branch}")));
    }

    private static string Commits(int count) => count == 1 ? "1 commit" : $"{count} commits";
}
