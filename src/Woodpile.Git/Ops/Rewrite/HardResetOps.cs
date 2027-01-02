using Woodpile.Git.Model;
using Woodpile.Git.Running;
using Woodpile.Platform.Shell;

namespace Woodpile.Git.Ops;

/// <summary>"git reset --hard" that first moves the files that git has no copy of to the bin.</summary>
public sealed class HardResetOps
{
    private readonly RepoSession _session;
    private readonly IPlatformShell _shell;

    public HardResetOps(RepoSession session, IPlatformShell shell)
    {
        _session = session;
        _shell = shell;
    }

    /// <summary>What a hard reset to <paramref name="commit"/> destroys. Changes nothing.</summary>
    public async Task<ResetScan> ScanAsync(string commit, CancellationToken cancellationToken = default)
    {
        if (await new HiddenEditCheck(_session.Runner).ReadResetRefusalAsync(_session.RepoPath, cancellationToken).ConfigureAwait(false) is { } hidden)
        {
            return new ResetScan([], hidden);
        }

        var scan = await new ResetCollisionReader(_session.Runner).ReadAsync(_session.RepoPath, commit, cancellationToken).ConfigureAwait(false);
        return DiscardCopyOps.FindAnotherNameOnWindows(scan.Files) is { } unsafePath
            ? new ResetScan([], $"Windows reads the name '{unsafePath}' as another file. Delete it with the program that made it, then try again.")
            : scan;
    }

    /// <summary>The changes of the status that a hard reset to <paramref name="commit"/> discards.</summary>
    public async Task<IReadOnlyList<FileChange>> ReadLostChangesAsync(string commit, CancellationToken cancellationToken = default)
    {
        var changes = (await _session.ReadStatusAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Changes;
        var submodules = changes
            .Where(change => change.IsSubmodule && Directory.Exists(Path.Combine(_session.RepoPath, change.Path)))
            .Select(change => change.Path)
            .ToHashSet(StringComparer.Ordinal);
        if (submodules.Count == 0)
        {
            return changes;
        }

        var recurse = await _session.Runner.RunAsync(
            _session.RepoPath,
            ["config", "--type=bool", "--default=false", "--get", "submodule.recurse"],
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (recurse.StandardOutput.Trim() == "true")
        {
            return changes;
        }

        // git keeps the folder of a submodule, unless the commit has a file at its path.
        var entries = await _session.Runner.RunAsync(
            _session.RepoPath,
            ["ls-tree", "-z", commit, "--", .. submodules],
            cancellationToken: cancellationToken).ConfigureAwait(false);
        foreach (var entry in entries.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = entry.Split('\t', 2);
            if (parts[0].Split(' ')[1] == "blob")
            {
                submodules.Remove(parts[1]);
            }
        }

        return changes.Where(change => !submodules.Contains(change.Path)).ToList();
    }

    /// <param name="confirmed">The files of the scan that the question showed. With other files now, nothing changes.</param>
    public async Task ResetAsync(string commit, IReadOnlyList<string> confirmed, CancellationToken cancellationToken = default)
    {
        await new HiddenEditCheck(_session.Runner).ForHardResetAsync(_session.RepoPath, cancellationToken).ConfigureAwait(false);
        var scan = await ScanAsync(commit, cancellationToken).ConfigureAwait(false);
        if (scan.Refusal is not null)
        {
            throw new InvalidOperationException($"Nothing was reset. {scan.Refusal}");
        }

        if (!scan.Files.SequenceEqual(confirmed, StringComparer.Ordinal))
        {
            throw new InvalidOperationException(
                "Nothing was reset. The untracked files that the reset would overwrite changed while the question was open. Reset again to see them.");
        }

        var rewrite = new RewriteOps(_session.Runner);
        if (confirmed.Count == 0)
        {
            await rewrite.ResetWithBackupAsync(_session.RepoPath, commit, ResetMode.Hard, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (File.Exists(Path.Combine(_session.GitDir, "index.lock")))
        {
            throw new InvalidOperationException(
                "Nothing was reset. Another git process is running, or it left the file index.lock in the git folder.");
        }

        await rewrite.CreateBackupAsync(_session.RepoPath, null, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        // From the first file in the bin, a cancel would leave the files gone and the branch where it was.
        var moved = 0;
        try
        {
            foreach (var file in confirmed)
            {
                _shell.DeleteToRecycleBin(Path.Combine(_session.RepoPath, file.TrimEnd('/').Replace('/', Path.DirectorySeparatorChar)));
                moved++;
            }

            var left = await ScanAsync(commit, CancellationToken.None).ConfigureAwait(false);
            if (left.Refusal is not null || left.Files.Count > 0)
            {
                throw new InvalidOperationException(left.Refusal ?? $"{left.Files[0]} is still on disk.");
            }

            await new MergeOps(_session.Runner)
                .ApplyResetAsync(_session.RepoPath, commit, ResetMode.Hard, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is GitException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            var reason = exception is GitException git ? git.StandardError.Trim() : exception.Message;
            throw new InvalidOperationException(
                $"The reset did not finish. {moved} of {confirmed.Count} untracked files are in the {PlatformShell.TrashName}. {reason}",
                exception);
        }
    }
}
