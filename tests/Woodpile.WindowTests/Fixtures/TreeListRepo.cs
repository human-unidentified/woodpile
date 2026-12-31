using System.Globalization;
using System.Text;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.WindowTests.Fixtures;

/// <summary>Repositories where each tree list of the app shows the same rows.</summary>
internal static class TreeListRepo
{
    private static readonly string[] Names = ["a/deep/x", "a/one", "a/two", "main"];

    /// <summary>The files and the branches have the same names: a folder with a folder inside, and a row with no folder.</summary>
    public static TempRepo Create(TreeKind kind) =>
        RepoStart.Create($"tree-list:{kind}", repo =>
        {
            WriteAll(repo, "first");
            repo.Commit("Add files");
            foreach (var name in Names.Where(name => name != "main"))
            {
                repo.Branch(name);
            }

            WriteAll(repo, "changed");
            if (kind == TreeKind.Staged)
            {
                repo.Run("add", "-A");
            }
        });

    /// <summary>
    /// Each tree list has a folder "big" with many rows. The files are only in git, so all of them are
    /// deleted files in Changes. This is much faster than thousands of files on the disk.
    /// </summary>
    public static TempRepo CreateBig(TreeKind kind, int rows) =>
        RepoStart.Create($"tree-list-big:{kind}:{rows}", repo =>
        {
            var stream = new StringBuilder("commit refs/heads/main\n")
                .Append("committer Author <author@example.invalid> 1700000000 +0000\ndata 0\n");
            for (var number = 0; number < rows; number++)
            {
                stream.Append(CultureInfo.InvariantCulture, $"M 100644 inline big/{number:00000}\ndata 0\n\n");
            }

            repo.Runner.RunAsync(repo.RepoPath, ["fast-import", "--quiet"], new GitOptions { StandardInput = stream.ToString() })
                .GetAwaiter().GetResult();
            if (kind != TreeKind.Staged)
            {
                repo.Run("read-tree", "HEAD");
            }

            if (kind == TreeKind.Branches)
            {
                // Git writes one file for each new branch, and that takes seconds.
                var commit = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
                var refs = Enumerable.Range(0, rows).Select(number => $"{commit} refs/heads/big/{number:00000}\n");
                File.WriteAllText(Path.Combine(repo.RepoPath, ".git", "packed-refs"), "# pack-refs with: sorted \n" + string.Concat(refs));
            }
        });

    private static void WriteAll(TempRepo repo, string content)
    {
        foreach (var name in Names)
        {
            repo.WriteFile(name, content);
        }
    }
}
