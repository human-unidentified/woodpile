using System.Globalization;
using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Parsing;

public sealed class RefParser
{
    private const string LocalBranchPrefix = "refs/heads/";
    private const string SymbolicPrefix = "ref:";
    private const string FormatArgument =
        "--format=%(refname)%00%(objectname)%00%(*objectname)%00%(upstream)%00%(upstream:track,nobracket)%00%(HEAD)%00%(upstream:remoteref)";

    private readonly GitRunner _runner;

    public RefParser(GitRunner runner)
    {
        _runner = runner;
    }

    public async Task<IReadOnlyList<RefInfo>> ReadRefsAsync(
        string repoPath,
        CancellationToken cancellationToken = default) =>
        (await ReadRefsSnapshotAsync(repoPath, cancellationToken).ConfigureAwait(false)).Refs;

    public async Task<RefSnapshot> ReadRefsSnapshotAsync(
        string repoPath,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["for-each-ref", FormatArgument, "refs/heads", "refs/remotes", "refs/tags"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return new RefSnapshot(result.StandardOutput, ParseRefs(result.StandardOutput));
    }

    public Task<HeadInfo> ReadHeadAsync(
        string repoPath,
        CancellationToken cancellationToken = default) =>
        ReadHeadAsync(repoPath, StateFile.ReadAsync, cancellationToken);

    internal async Task<HeadInfo> ReadHeadAsync(
        string repoPath,
        Func<string, CancellationToken, Task<string>> readHeadFile,
        CancellationToken cancellationToken)
    {
        string[] arguments = ["rev-parse", "--absolute-git-dir"];
        var result = await _runner.RunAsync(
            repoPath, arguments, new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var path = Path.Combine(TrimLineEnd(result.StandardOutput), "HEAD");
        try
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var target = new FileInfo(path).LinkTarget;
                var snapshot = target;
                try
                {
                    snapshot ??= await readHeadFile(path, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    if (target != new FileInfo(path).LinkTarget)
                    {
                        continue;
                    }

                    throw;
                }

                // Opening a regular HEAD can follow a symlink installed after the first check.
                if (target != new FileInfo(path).LinkTarget)
                {
                    continue;
                }

                return target is null
                    ? await ResolveHeadSnapshotAsync(repoPath, snapshot, cancellationToken).ConfigureAwait(false)
                    : await ResolveHeadLinkAsync(repoPath, target, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new GitException(_runner.ExecutablePath, arguments, repoPath, 1, $"Could not read HEAD: {exception.Message}");
        }

        throw new GitException(_runner.ExecutablePath, arguments, repoPath, 1, "HEAD changed while it was being read.");
    }

    private async Task<HeadInfo> ResolveHeadLinkAsync(
        string repoPath,
        string target,
        CancellationToken cancellationToken)
    {
        var reference = target.Replace(Path.DirectorySeparatorChar, '/');
        if (!reference.StartsWith("refs/", StringComparison.Ordinal))
        {
            throw new GitException(_runner.ExecutablePath, ["rev-parse", "--absolute-git-dir"], repoPath, 1, "Invalid HEAD link target.");
        }

        await _runner.RunAsync(repoPath, ["check-ref-format", reference],
            new GitOptions { BackgroundRead = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return await ReadAttachedHeadAsync(repoPath, reference, cancellationToken).ConfigureAwait(false);
    }

    internal async Task<HeadInfo> ResolveHeadSnapshotAsync(
        string repoPath,
        string snapshot,
        CancellationToken cancellationToken)
    {
        if (snapshot.EndsWith('\n'))
        {
            snapshot = snapshot[..^1];
        }

        if (snapshot.EndsWith('\r'))
        {
            snapshot = snapshot[..^1];
        }

        snapshot = snapshot.TrimEnd(' ', '\t');
        if (snapshot == "ref: refs/heads/.invalid")
        {
            return await ReadReftableHeadAsync(repoPath, cancellationToken).ConfigureAwait(false);
        }

        if (snapshot.StartsWith(SymbolicPrefix, StringComparison.Ordinal))
        {
            var reference = snapshot[SymbolicPrefix.Length..].TrimStart(' ', '\t');
            if (reference.StartsWith("refs/", StringComparison.Ordinal) && !reference.Any(c => c is < ' ' or '\u007f'))
            {
                return await ReadAttachedHeadAsync(repoPath, reference, cancellationToken).ConfigureAwait(false);
            }
        }

        if (IsObjectId(snapshot))
        {
            return new HeadInfo(true, null, snapshot.ToLowerInvariant());
        }

        throw new GitException(_runner.ExecutablePath, ["rev-parse", "--absolute-git-dir"], repoPath, 1, "Invalid HEAD contents.");
    }

    private async Task<HeadInfo> ReadAttachedHeadAsync(
        string repoPath,
        string reference,
        CancellationToken cancellationToken)
    {
        // Resolve Git's bounded symbolic chain from the sampled ref, even when the terminal branch is unborn.
        string[] arguments = ["symbolic-ref", "--quiet", "--", reference];
        var symbolic = await _runner.RunAsync(
            repoPath, arguments, new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (symbolic.ExitCode == 0)
        {
            reference = TrimLineEnd(symbolic.StandardOutput);
        }
        else if (symbolic.ExitCode != 1)
        {
            throw new GitException(_runner.ExecutablePath, arguments, repoPath, symbolic.ExitCode, symbolic.StandardError);
        }

        var sha = await TryReadRefOidAsync(repoPath, reference, cancellationToken).ConfigureAwait(false);
        var branch = reference.StartsWith(LocalBranchPrefix, StringComparison.Ordinal)
            ? reference[LocalBranchPrefix.Length..]
            : reference;
        return new HeadInfo(false, branch, sha);
    }

    private async Task<HeadInfo> ReadReftableHeadAsync(string repoPath, CancellationToken cancellationToken)
    {
        string[] arguments = ["for-each-ref", "--include-root-refs", "--format=%(flag)%00%(objectname)", "HEAD"];
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var root = await _runner.RunAsync(
                repoPath, arguments, new GitOptions { BackgroundRead = true },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            var fields = TrimLineEnd(root.StandardOutput).Split('\0');
            if (fields is ["", var oid] && IsObjectId(oid))
            {
                return new HeadInfo(true, null, oid);
            }

            // The iterator omits unborn HEAD. A symbolic result is sufficient; only a detached result needs another snapshot.
            string[] symbolicArgs = ["symbolic-ref", "--no-recurse", "--quiet", "HEAD"];
            var symbolic = await _runner.RunAsync(
                repoPath, symbolicArgs, new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (symbolic.ExitCode == 0)
            {
                return await ReadAttachedHeadAsync(repoPath, TrimLineEnd(symbolic.StandardOutput), cancellationToken)
                    .ConfigureAwait(false);
            }

            if (symbolic.ExitCode != 1)
            {
                throw new GitException(_runner.ExecutablePath, symbolicArgs, repoPath, symbolic.ExitCode, symbolic.StandardError);
            }
        }

        throw new GitException(_runner.ExecutablePath, arguments, repoPath, 1, "Could not read a HEAD snapshot.");
    }

    internal async Task<string?> TryReadRefOidAsync(
        string repoPath,
        string reference,
        CancellationToken cancellationToken)
    {
        string[] arguments = ["for-each-ref", "--format=%(refname)%00%(objectname)", "--", reference];
        var result = await _runner.RunAsync(
            repoPath, arguments, new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        foreach (var record in result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = TrimLineEnd(record).Split('\0');
            if (fields is [var name, var oid] && name == reference && IsObjectId(oid))
            {
                return oid;
            }
        }

        if (!string.IsNullOrEmpty(result.StandardError))
        {
            throw new GitException(_runner.ExecutablePath, arguments, repoPath, 1, result.StandardError);
        }

        return null;
    }

    private static bool IsObjectId(string value) =>
        value.Length is 40 or 64 && value.All(char.IsAsciiHexDigit);

    private static string TrimLineEnd(string value) => value.TrimEnd('\r', '\n');

    public static IReadOnlyList<RefInfo> ParseRefs(string output)
    {
        var refs = new List<RefInfo>();

        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Length == 0)
            {
                continue;
            }

            var fields = line.Split('\0');
            if (fields.Length < 6)
            {
                continue;
            }

            var refName = fields[0];
            RefKind kind;
            string name;

            if (refName.StartsWith("refs/heads/", StringComparison.Ordinal))
            {
                kind = RefKind.LocalBranch;
                name = refName["refs/heads/".Length..];
            }
            else if (refName.StartsWith("refs/remotes/", StringComparison.Ordinal))
            {
                kind = RefKind.RemoteBranch;
                name = refName["refs/remotes/".Length..];
            }
            else if (refName.StartsWith("refs/tags/", StringComparison.Ordinal))
            {
                kind = RefKind.Tag;
                name = refName["refs/tags/".Length..];
            }
            else
            {
                continue;
            }

            var peeledSha = fields[2];
            var targetSha = peeledSha.Length > 0 ? peeledSha : fields[1];
            var upstreamRef = string.IsNullOrEmpty(fields[3]) ? null : fields[3];
            var upstream = NormalizeUpstream(fields[3]);
            var (ahead, behind) = ParseTrack(fields[4]);
            var isCurrent = fields[5].Trim() == "*";
            var upstreamRemoteRef = fields.Length > 6 && fields[6].Length > 0 ? fields[6] : null;

            refs.Add(new RefInfo(name, kind, targetSha, upstream, ahead, behind, isCurrent, upstreamRef, upstreamRemoteRef));
        }

        return refs;
    }

    public static (int Ahead, int Behind) ParseTrack(string track)
    {
        var ahead = 0;
        var behind = 0;

        if (string.IsNullOrWhiteSpace(track))
        {
            return (0, 0);
        }

        foreach (var part in track.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var value = part.Trim();
            if (value.StartsWith("ahead ", StringComparison.Ordinal))
            {
                int.TryParse(value["ahead ".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out ahead);
            }
            else if (value.StartsWith("behind ", StringComparison.Ordinal))
            {
                int.TryParse(value["behind ".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out behind);
            }
        }

        return (ahead, behind);
    }

    private static string? NormalizeUpstream(string upstream)
    {
        if (string.IsNullOrEmpty(upstream))
        {
            return null;
        }

        if (upstream.StartsWith("refs/remotes/", StringComparison.Ordinal))
        {
            return upstream["refs/remotes/".Length..];
        }

        if (upstream.StartsWith("refs/heads/", StringComparison.Ordinal))
        {
            return upstream["refs/heads/".Length..];
        }

        return upstream;
    }
}
