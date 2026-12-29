using System.Globalization;
using Woodpile.Git.Model;
using Woodpile.Git.Running;
using Woodpile.Platform.Storage;

namespace Woodpile.Git.Parsing;

public sealed class RefParser
{
    private const string LocalBranchPrefix = "refs/heads/";
    private const string SymbolicPrefix = "ref:";
    private const int SymbolicRefDepthLimit = 5;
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
        ReadHeadAsync(repoPath, RegularFile.ReadAsync, cancellationToken);

    internal async Task<HeadInfo> ReadHeadAsync(
        string repoPath,
        Func<string, CancellationToken, Task<string?>> readHeadFile,
        CancellationToken cancellationToken)
    {
        string[] arguments = ["rev-parse", "--absolute-git-dir", "--show-object-format"];
        var result = await _runner.RunAsync(
            repoPath, arguments, new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var metadata = TrimLineEnd(result.StandardOutput);
        var separator = metadata.LastIndexOf('\n');
        var oidLength = separator >= 0 ? metadata[(separator + 1)..] switch
        {
            "sha1" => 40,
            "sha256" => 64,
            _ => 0,
        } : 0;
        if (oidLength == 0)
        {
            throw new GitException(_runner.ExecutablePath, arguments, repoPath, 1, "Unknown repository object format.");
        }

        var path = Path.Combine(TrimLineEnd(metadata[..separator]), "HEAD");
        string? target;
        string? snapshot;
        try
        {
            (target, snapshot) = await ReadRefFileAsync(path, readHeadFile, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new GitException(_runner.ExecutablePath, arguments, repoPath, 1, $"Could not read HEAD: {exception.Message}");
        }

        return target is not null
            ? await ResolveHeadLinkAsync(repoPath, target, oidLength, cancellationToken).ConfigureAwait(false)
            : await ResolveHeadSnapshotAsync(repoPath, snapshot!, oidLength, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<(string? Target, string? Contents)> ReadRefFileAsync(
        string path,
        Func<string, CancellationToken, Task<string?>> readRegularFile,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var target = new FileInfo(path).LinkTarget;
            string? snapshot;
            try
            {
                snapshot = target is null ? await readRegularFile(path, cancellationToken).ConfigureAwait(false) : null;
            }
            catch (FileNotFoundException) when (target != new FileInfo(path).LinkTarget)
            {
                continue;
            }

            if ((target is not null || snapshot is not null) && target == new FileInfo(path).LinkTarget)
            {
                return (target, snapshot);
            }
        }

        throw new IOException("The ref changed while it was being read.");
    }

    private async Task<HeadInfo> ResolveHeadLinkAsync(
        string repoPath,
        string target,
        int oidLength,
        CancellationToken cancellationToken)
    {
        var reference = target.Replace(Path.DirectorySeparatorChar, '/');
        if (!reference.StartsWith("refs/", StringComparison.Ordinal))
        {
            throw new GitException(_runner.ExecutablePath, ["rev-parse", "--absolute-git-dir"], repoPath, 1, "Invalid HEAD link target.");
        }

        await _runner.RunAsync(repoPath, ["check-ref-format", reference],
            new GitOptions { BackgroundRead = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return await ReadAttachedHeadAsync(repoPath, reference, oidLength, cancellationToken).ConfigureAwait(false);
    }

    internal async Task<HeadInfo> ResolveHeadSnapshotAsync(
        string repoPath,
        string snapshot,
        int oidLength,
        CancellationToken cancellationToken)
    {
        snapshot = TrimRefFileEnd(snapshot);
        if (snapshot == "ref: refs/heads/.invalid")
        {
            return await ReadReftableHeadAsync(repoPath, oidLength, cancellationToken).ConfigureAwait(false);
        }

        if (snapshot.StartsWith(SymbolicPrefix, StringComparison.Ordinal))
        {
            var reference = snapshot[SymbolicPrefix.Length..].TrimStart(' ', '\t');
            if (reference.StartsWith("refs/", StringComparison.Ordinal) && !reference.Any(c => c is < ' ' or '\u007f'))
            {
                return await ReadAttachedHeadAsync(repoPath, reference, oidLength, cancellationToken).ConfigureAwait(false);
            }
        }

        if (snapshot.Length == oidLength && IsObjectId(snapshot))
        {
            return new HeadInfo(true, null, snapshot.ToLowerInvariant());
        }

        throw new GitException(_runner.ExecutablePath, ["rev-parse", "--absolute-git-dir"], repoPath, 1, "Invalid HEAD contents.");
    }

    private async Task<HeadInfo> ReadAttachedHeadAsync(
        string repoPath,
        string reference,
        int oidLength,
        CancellationToken cancellationToken)
    {
        // The sampled HEAD already used the first hop of Git's ref depth limit.
        // Git before 2.44 cannot verify pseudorefs such as ORIG_HEAD with show-ref.
        var legacyGit = _runner.Version is { } version && version < new GitVersion(2, 44, 0);
        for (var depth = 1; depth < SymbolicRefDepthLimit; depth++)
        {
            if (reference.Equals("HEAD", StringComparison.OrdinalIgnoreCase)
                || await IsQualifiedCurrentHeadAsync(repoPath, reference, cancellationToken).ConfigureAwait(false))
            {
                break;
            }

            string[] arguments = ["symbolic-ref", "--quiet", "--no-recurse", "--", reference];
            if (!legacyGit)
            {
                var symbolic = await _runner.RunAsync(
                    repoPath, arguments, new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                switch (symbolic.ExitCode)
                {
                    case 0:
                        reference = TrimLineEnd(symbolic.StandardOutput);
                        continue;
                    case 1:
                        break;
                    case 129:
                        legacyGit = true;
                        break;
                    default:
                        throw new GitException(_runner.ExecutablePath, arguments, repoPath, symbolic.ExitCode, symbolic.StandardError);
                }
            }

            string? oid = null;
            if (legacyGit)
            {
                var (nextRef, looseOid) = await ReadLegacyRefAsync(repoPath, reference, oidLength, cancellationToken).ConfigureAwait(false);
                if (nextRef is not null)
                {
                    reference = nextRef;
                    continue;
                }

                oid = looseOid;
            }

            oid ??= await ReadTerminalOidAsync(repoPath, reference, oidLength, cancellationToken).ConfigureAwait(false);
            var branch = reference.StartsWith(LocalBranchPrefix, StringComparison.Ordinal)
                ? reference[LocalBranchPrefix.Length..]
                : reference;
            return new HeadInfo(false, branch, oid);
        }

        throw new GitException(_runner.ExecutablePath, ["symbolic-ref", "HEAD"], repoPath, 1, "Invalid HEAD symbolic ref chain.");
    }

    private async Task<bool> IsQualifiedCurrentHeadAsync(string repoPath, string reference, CancellationToken cancellationToken)
    {
        var mainHead = reference.Equals("main-worktree/HEAD", StringComparison.OrdinalIgnoreCase);
        var linkedHead = reference.StartsWith("worktrees/", StringComparison.Ordinal)
            && reference.EndsWith("/HEAD", StringComparison.OrdinalIgnoreCase);
        if (!mainHead && !linkedHead)
        {
            return false;
        }

        var result = await _runner.RunAsync(
            repoPath, ["rev-parse", "--absolute-git-dir", "--path-format=absolute", "--git-common-dir"],
            new GitOptions { BackgroundRead = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
        var paths = TrimLineEnd(result.StandardOutput).Split('\n', 2);
        var gitDirectory = Path.GetFullPath(TrimLineEnd(paths[0]));
        var commonDirectory = Path.GetFullPath(paths[1]);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return gitDirectory.Equals(commonDirectory, comparison)
            ? mainHead
            : reference.Equals($"worktrees/{Path.GetFileName(gitDirectory)}/HEAD", comparison);
    }

    private async Task<(string? NextRef, string? Oid)> ReadLegacyRefAsync(
        string repoPath,
        string reference,
        int oidLength,
        CancellationToken cancellationToken)
    {
        // Only loose refs can be symbolic in the files backend used by older Git.
        await _runner.RunAsync(repoPath, ["check-ref-format", "--allow-onelevel", reference],
            new GitOptions { BackgroundRead = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
        string[] arguments = ["rev-parse", "--path-format=absolute", "--git-path", reference];
        var result = await _runner.RunAsync(repoPath, arguments, new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var path = TrimLineEnd(result.StandardOutput);
        try
        {
            var (target, snapshot) = await ReadRefFileAsync(path, RegularFile.ReadAsync, cancellationToken).ConfigureAwait(false);
            if (target is not null)
            {
                return (target.Replace(Path.DirectorySeparatorChar, '/'), null);
            }

            var contents = TrimRefFileEnd(snapshot!);
            if (contents.StartsWith(SymbolicPrefix, StringComparison.Ordinal))
            {
                return (contents[SymbolicPrefix.Length..].TrimStart(' ', '\t'), null);
            }

            if (contents.Length == oidLength && IsObjectId(contents))
            {
                await _runner.RunAsync(repoPath, ["cat-file", "-e", contents],
                    new GitOptions { BackgroundRead = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
                return (null, contents.ToLowerInvariant());
            }
        }
        catch (FileNotFoundException)
        {
            return (null, null);
        }
        catch (IOException) when (Directory.Exists(path))
        {
            return (null, null);
        }

        throw new GitException(_runner.ExecutablePath, arguments, repoPath, 1, "Invalid loose ref.");
    }

    private async Task<string?> ReadTerminalOidAsync(
        string repoPath,
        string reference,
        int oidLength,
        CancellationToken cancellationToken)
    {
        string[] arguments = ["show-ref", "--verify", "--hash", "--", reference];
        var options = new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 128 };
        var result = await _runner.RunAsync(repoPath, arguments, options,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.ExitCode == 0)
        {
            return TrimLineEnd(result.StandardOutput);
        }

        if (_runner.Version is null && reference.All(c => char.IsAsciiLetterUpper(c) || c is '_' or '-'))
        {
            var (_, oid) = await ReadLegacyRefAsync(repoPath, reference, oidLength, cancellationToken).ConfigureAwait(false);
            if (oid is not null)
            {
                return oid;
            }
        }

        if (_runner.Version is not { } version || version >= new GitVersion(2, 43, 0))
        {
            var exists = await _runner.RunAsync(repoPath, ["show-ref", "--exists", "--", reference],
                options with { NormalExitCode = 2 }, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (exists.ExitCode == 2)
            {
                return null;
            }

            if (exists.ExitCode != 129)
            {
                throw new GitException(_runner.ExecutablePath, arguments, repoPath, result.ExitCode, result.StandardError);
            }
        }

        var quiet = await _runner.RunAsync(repoPath, ["show-ref", "--verify", "--quiet", "--", reference],
            options with { NormalExitCode = 1 }, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (quiet.ExitCode == 1)
        {
            return null;
        }

        throw new GitException(_runner.ExecutablePath, arguments, repoPath, result.ExitCode, result.StandardError);
    }

    private async Task<HeadInfo> ReadReftableHeadAsync(string repoPath, int oidLength, CancellationToken cancellationToken)
    {
        string[] arguments = ["for-each-ref", "--include-root-refs", "--format=%(flag)%00%(objectname)", "HEAD"];
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var root = await _runner.RunAsync(
                repoPath, arguments, new GitOptions { BackgroundRead = true },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            var fields = TrimLineEnd(root.StandardOutput).Split('\0');
            if (fields is ["", var oid] && oid.Length == oidLength && IsObjectId(oid))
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
                return await ReadAttachedHeadAsync(repoPath, TrimLineEnd(symbolic.StandardOutput), oidLength, cancellationToken)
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

    private static string TrimRefFileEnd(string value) => value.TrimEnd(' ', '\t', '\r', '\n');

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
