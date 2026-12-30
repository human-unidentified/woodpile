using System.Globalization;
using System.Text;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>
/// Writes a commit whose tree holds the current working content of given paths. It uses a temporary index in the
/// git folder, so the real index and index.lock are never touched.
/// </summary>
internal static class WorktreeTreeWriter
{
    private const string IdentityName = "Woodpile";
    private const string IdentityEmail = "woodpile@localhost";

    public static async Task<string> WriteCommitAsync(
        GitRunner runner,
        string repoPath,
        IReadOnlyList<string> paths,
        string message,
        string? parentSha,
        CancellationToken cancellationToken)
    {
        if (paths.Count == 0)
        {
            throw new ArgumentException("At least one path is required.", nameof(paths));
        }

        var gitDirText = (await runner.RunAsync(
            repoPath,
            ["rev-parse", "--absolute-git-dir"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false)).StandardOutput.TrimEnd('\r', '\n');
        var gitDir = Path.GetFullPath(gitDirText);
        var tempIndex = Path.Combine(gitDir, $"woodpile-backup-{Guid.NewGuid():N}.index");
        try
        {
            await SeedModesAsync(runner, repoPath, tempIndex, paths, cancellationToken).ConfigureAwait(false);

            var indexEnvironment = new Dictionary<string, string> { ["GIT_INDEX_FILE"] = tempIndex };
            await runner.RunAsync(
                repoPath,
                ["add", "--force", "--pathspec-from-file=-", "--pathspec-file-nul", "--"],
                new GitOptions
                {
                    StandardInput = string.Concat(paths.Select(path => path + "\0")),
                    AdditionalEnvironment = indexEnvironment,
                },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            var tree = (await runner.RunAsync(
                repoPath,
                ["write-tree"],
                new GitOptions { AdditionalEnvironment = indexEnvironment },
                cancellationToken: cancellationToken).ConfigureAwait(false)).StandardOutput.Trim();

            var arguments = new List<string> { "-c", "i18n.commitEncoding=UTF-8", "commit-tree", tree };
            if (!string.IsNullOrEmpty(parentSha))
            {
                arguments.Add("-p");
                arguments.Add(parentSha);
            }

            arguments.Add("-F");
            arguments.Add("-");
            var now = DateTimeOffset.Now;
            var date = now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);
            var commitEnvironment = new Dictionary<string, string>
            {
                ["GIT_AUTHOR_NAME"] = IdentityName,
                ["GIT_AUTHOR_EMAIL"] = IdentityEmail,
                ["GIT_AUTHOR_DATE"] = date,
                ["GIT_COMMITTER_NAME"] = IdentityName,
                ["GIT_COMMITTER_EMAIL"] = IdentityEmail,
                ["GIT_COMMITTER_DATE"] = date,
            };
            return (await runner.RunAsync(
                repoPath,
                arguments,
                new GitOptions
                {
                    StandardInput = message.EndsWith('\n') ? message : message + "\n",
                    AdditionalEnvironment = commitEnvironment,
                },
                cancellationToken: cancellationToken).ConfigureAwait(false)).StandardOutput.Trim();
        }
        finally
        {
            DeleteFile(tempIndex);
            DeleteFile(tempIndex + ".lock");
        }
    }

    // On Windows core.filemode is false, so "git add" in an empty index would forget an executable mode.
    // Seeding the entries keeps the mode of the real index, and "git add" still updates content and symlinks.
    private static async Task SeedModesAsync(
        GitRunner runner,
        string repoPath,
        string tempIndex,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken)
    {
        var wanted = paths.ToHashSet(StringComparer.Ordinal);
        var listing = await runner.RunAsync(
            repoPath,
            ["ls-files", "--stage", "-z"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var entries = new StringBuilder();
        foreach (var token in listing.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = token.IndexOf('\t');
            if (tab >= 0 && wanted.Contains(token[(tab + 1)..]))
            {
                entries.Append(token).Append('\0');
            }
        }

        if (entries.Length == 0)
        {
            return;
        }

        await runner.RunAsync(
            repoPath,
            ["update-index", "-z", "--index-info"],
            new GitOptions
            {
                StandardInput = entries.ToString(),
                AdditionalEnvironment = new Dictionary<string, string> { ["GIT_INDEX_FILE"] = tempIndex },
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static void DeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
