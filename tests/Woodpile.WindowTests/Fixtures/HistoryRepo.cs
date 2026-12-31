using System.Globalization;
using System.Text;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.WindowTests.Fixtures;

/// <summary>A repository with a long line of commits. Its history has the newest commit in row 0.</summary>
internal static class HistoryRepo
{
    public static TempRepo Create(int commits) =>
        RepoStart.Create($"history:{commits}", repo => Fill(repo, commits));

    public static void Fill(TempRepo repo, int commits)
    {
        // One import is much faster than one "git commit" for each row.
        var stream = new StringBuilder();
        for (var number = 1; number <= commits; number++)
        {
            var subject = Subject(number);
            var author = $"Author {number} <author@example.invalid> {1_700_000_000 + (number * 60)} +0000";
            stream.Append("commit refs/heads/main\n")
                .Append(CultureInfo.InvariantCulture, $"author {author}\ncommitter {author}\n")
                .Append(CultureInfo.InvariantCulture, $"data {subject.Length}\n{subject}\n")
                .Append(CultureInfo.InvariantCulture, $"M 100644 inline file.txt\ndata {subject.Length}\n{subject}\n");
        }

        repo.Runner.RunAsync(repo.RepoPath, ["fast-import", "--quiet"], new GitOptions { StandardInput = stream.ToString() })
            .GetAwaiter().GetResult();
        repo.Run("reset", "--quiet", "--hard");
    }

    public static string Subject(int number) => $"Change {number:0000}";
}
