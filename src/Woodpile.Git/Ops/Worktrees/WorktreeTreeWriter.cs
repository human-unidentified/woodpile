using System.Globalization;
using System.Text;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>
/// Writes a commit whose tree holds the current working content of given paths. It stores the raw bytes of each
/// file, without clean filters or line ending conversion, and uses a temporary index in the git folder, so the
/// real index and index.lock are never touched.
/// </summary>
internal static class WorktreeTreeWriter
{
    private const string IdentityName = "Woodpile";
    private const string IdentityEmail = "woodpile@localhost";

    // A copy of the index must not start the fsmonitor daemon or write shared index files.
    private static readonly string[] PlainIndex =
        ["-c", "core.fsmonitor=false", "-c", "core.splitIndex=false", "-c", "core.untrackedCache=false"];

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
        var tempIndex = Path.Combine(Path.GetFullPath(gitDirText), $"woodpile-backup-{Guid.NewGuid():N}.index");
        var tree = await WriteTreeAsync(runner, repoPath, tempIndex, baseIndex: null, paths, removedPaths: [], cancellationToken)
            .ConfigureAwait(false);
        return await WriteCommitObjectAsync(runner, repoPath, tree, message, parentSha, cancellationToken).ConfigureAwait(false);
    }

    /// <param name="tempIndex">A path that no other file uses. The file is deleted at the end.</param>
    /// <param name="baseIndex">The tree starts with the entries of a copy of this index. Null starts empty.</param>
    /// <param name="removedPaths">Entries of the base index that the tree must not have.</param>
    public static async Task<string> WriteTreeAsync(
        GitRunner runner,
        string repoPath,
        string tempIndex,
        string? baseIndex,
        IReadOnlyList<string> paths,
        IReadOnlyList<string> removedPaths,
        CancellationToken cancellationToken)
    {
        try
        {
            var indexModes = await ReadIndexModesAsync(runner, repoPath, cancellationToken).ConfigureAwait(false);
            var useFileMode = UseWorktreeFileMode(await ReadFileModeConfigAsync(runner, repoPath, cancellationToken).ConfigureAwait(false));
            var modes = new string[paths.Count];
            var blobs = new string[paths.Count];
            var regular = new List<(int Index, string Path)>();
            for (var i = 0; i < paths.Count; i++)
            {
                var path = paths[i];
                var full = ToFullPath(repoPath, path);
                if (ReadLinkTarget(full) is { } target)
                {
                    modes[i] = "120000";
                    blobs[i] = await HashRawTextAsync(runner, repoPath, target, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    modes[i] = ModeOf(full, indexModes.GetValueOrDefault(path), useFileMode);
                    regular.Add((i, path));
                }
            }

            await HashRawFilesAsync(runner, repoPath, regular, blobs, cancellationToken).ConfigureAwait(false);
            if (baseIndex is not null)
            {
                await CopyIndexAsync(baseIndex, tempIndex, cancellationToken).ConfigureAwait(false);
            }

            var environment = new Dictionary<string, string>
            {
                ["GIT_INDEX_FILE"] = tempIndex,
                [AskPass.ModeVariable] = AskPass.DenyMode,
            };
            if (removedPaths.Count > 0)
            {
                await runner.RunAsync(
                    repoPath,
                    [.. PlainIndex, "update-index", "--force-remove", "-z", "--stdin"],
                    new GitOptions
                    {
                        StandardInput = string.Join('\0', removedPaths) + "\0",
                        AdditionalEnvironment = environment,
                    },
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            if (paths.Count > 0)
            {
                var entries = new StringBuilder();
                for (var i = 0; i < paths.Count; i++)
                {
                    entries.Append(modes[i]).Append(' ').Append(blobs[i]).Append('\t').Append(paths[i]).Append('\0');
                }

                await runner.RunAsync(
                    repoPath,
                    [.. PlainIndex, "update-index", "-z", "--index-info"],
                    new GitOptions
                    {
                        StandardInput = entries.ToString(),
                        AdditionalEnvironment = environment,
                    },
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            // Without "--missing-ok" git downloads the missing files of a partial clone.
            return (await runner.RunAsync(
                repoPath,
                [.. PlainIndex, "write-tree", "--missing-ok"],
                new GitOptions { AdditionalEnvironment = environment },
                cancellationToken: cancellationToken).ConfigureAwait(false)).StandardOutput.Trim();
        }
        finally
        {
            DeleteFile(tempIndex);
            DeleteFile(tempIndex + ".lock");
        }
    }

    public static async Task<string> WriteCommitObjectAsync(
        GitRunner runner,
        string repoPath,
        string tree,
        string message,
        string? parentSha,
        CancellationToken cancellationToken)
    {
        var arguments = new List<string> { "-c", "i18n.commitEncoding=UTF-8", "commit-tree", tree };
        if (!string.IsNullOrEmpty(parentSha))
        {
            arguments.Add("-p");
            arguments.Add(parentSha);
        }

        arguments.Add("-F");
        arguments.Add("-");
        var date = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);
        var commitEnvironment = new Dictionary<string, string>
        {
            ["GIT_AUTHOR_NAME"] = IdentityName,
            ["GIT_AUTHOR_EMAIL"] = IdentityEmail,
            ["GIT_AUTHOR_DATE"] = date,
            ["GIT_COMMITTER_NAME"] = IdentityName,
            ["GIT_COMMITTER_EMAIL"] = IdentityEmail,
            ["GIT_COMMITTER_DATE"] = date,
            [AskPass.ModeVariable] = AskPass.DenyMode,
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

    private static async Task CopyIndexAsync(string source, string target, CancellationToken cancellationToken)
    {
        // Share Delete lets another git process replace the real index during the copy.
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<Dictionary<string, string>> ReadIndexModesAsync(
        GitRunner runner,
        string repoPath,
        CancellationToken cancellationToken)
    {
        var listing = await runner.RunAsync(
            repoPath,
            ["ls-files", "--stage", "-z"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var modes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var token in listing.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = token.IndexOf('\t');
            if (tab < 0 || token.Length < tab + 2)
            {
                continue;
            }

            var space = token.IndexOf(' ');
            if (space <= 0)
            {
                continue;
            }

            modes.TryAdd(token[(tab + 1)..], token[..space]);
        }

        return modes;
    }

    private static async Task<bool?> ReadFileModeConfigAsync(
        GitRunner runner,
        string repoPath,
        CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        var result = await runner.RunAsync(
            repoPath,
            ["config", "--bool", "--get", "core.filemode"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            return null;
        }

        return result.StandardOutput.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
    }

    private static bool UseWorktreeFileMode(bool? coreFileMode) =>
        !OperatingSystem.IsWindows() && coreFileMode != false;

    private static string ModeOf(string full, string? indexMode, bool useWorktreeFileMode)
    {
        if (!OperatingSystem.IsWindows() && useWorktreeFileMode)
        {
            try
            {
                const UnixFileMode execute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
                return (File.GetUnixFileMode(full) & execute) != 0 ? "100755" : "100644";
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
            }
        }

        return indexMode is "100755" or "100644" ? indexMode : "100644";
    }

    private static async Task HashRawFilesAsync(
        GitRunner runner,
        string repoPath,
        IReadOnlyList<(int Index, string Path)> files,
        string[] blobs,
        CancellationToken cancellationToken)
    {
        for (var start = 0; start < files.Count;)
        {
            var arguments = new List<string> { "hash-object", "-w", "--no-filters", "--" };
            var length = 0;
            var count = 0;
            while (start + count < files.Count && count < 200 && (count == 0 || length + files[start + count].Path.Length < 12000))
            {
                var path = files[start + count].Path;
                arguments.Add(path);
                length += path.Length + 1;
                count++;
            }

            var result = await runner.RunAsync(
                repoPath,
                arguments,
                new GitOptions(),
                cancellationToken: cancellationToken).ConfigureAwait(false);
            var chunk = result.StandardOutput
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .ToList();
            if (chunk.Count != count)
            {
                throw new InvalidOperationException("Git did not write every file to the backup.");
            }

            for (var i = 0; i < count; i++)
            {
                blobs[files[start + i].Index] = chunk[i];
            }

            start += count;
        }
    }

    private static async Task<string> HashRawTextAsync(
        GitRunner runner,
        string repoPath,
        string text,
        CancellationToken cancellationToken)
    {
        var result = await runner.RunAsync(
            repoPath,
            ["hash-object", "-w", "--no-filters", "--stdin"],
            new GitOptions { StandardInput = text },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.StandardOutput.Trim();
    }

    private static string ToFullPath(string repoPath, string path) =>
        Path.Combine(repoPath, path.Replace('/', Path.DirectorySeparatorChar));

    private static string? ReadLinkTarget(string full)
    {
        try
        {
            var target = new FileInfo(full).LinkTarget;
            if (target is not null)
            {
                return target;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }

        try
        {
            return new DirectoryInfo(full).LinkTarget;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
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
