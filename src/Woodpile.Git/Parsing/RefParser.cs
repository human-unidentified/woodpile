using System.Globalization;
using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Parsing;

public sealed class RefParser
{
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

    public async Task<HeadInfo> ReadHeadAsync(
        string repoPath,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["status", "--porcelain=v2", "--branch", "-z"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? ParseHead(result.StandardOutput) : new HeadInfo(true, null, null);
    }

    public static HeadInfo ParseHead(string output)
    {
        const string oidPrefix = "# branch.oid ";
        const string headPrefix = "# branch.head ";
        string? oid = null;
        string? head = null;
        foreach (var rawRecord in output.Split('\0'))
        {
            var record = rawRecord.TrimEnd('\r', '\n');
            if (record.StartsWith(oidPrefix, StringComparison.Ordinal))
            {
                oid = record[oidPrefix.Length..].Trim();
            }
            else if (record.StartsWith(headPrefix, StringComparison.Ordinal))
            {
                head = record[headPrefix.Length..].Trim();
            }
        }

        var sha = string.IsNullOrEmpty(oid) || string.Equals(oid, "(initial)", StringComparison.Ordinal)
            ? null
            : oid;
        if (string.IsNullOrEmpty(head) || string.Equals(head, "(detached)", StringComparison.Ordinal))
        {
            return new HeadInfo(true, null, sha);
        }

        return new HeadInfo(false, head, sha);
    }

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
