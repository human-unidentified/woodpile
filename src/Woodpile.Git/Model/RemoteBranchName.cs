namespace Woodpile.Git.Model;

public static class RemoteBranchName
{
    /// <summary>Splits "remote/branch". A remote name can have a slash, so the longest configured name wins.</summary>
    /// <returns>Null when no configured remote matches.</returns>
    public static (string Remote, string Branch)? Split(IEnumerable<string> remotes, string name)
    {
        var remote = remotes
            .Where(remote => name.Length > remote.Length + 1 && name.StartsWith(remote + "/", StringComparison.Ordinal))
            .MaxBy(remote => remote.Length);
        return remote is null ? null : (remote, name[(remote.Length + 1)..]);
    }

    // A custom refspec or a half finished "git remote rename" gives branches without a configured remote of that name.
    public static bool IsRemoteBranch(IReadOnlyList<RefInfo> refs, IEnumerable<string> remotes, string name) =>
        Split(remotes, name) is not null
        || refs.Any(reference => reference.Kind == RefKind.RemoteBranch && reference.Name == name);

    /// <summary>The branch name without the remote. Without a configured remote it cuts at the first slash.</summary>
    public static string LocalName(IEnumerable<string> remotes, string name) =>
        Split(remotes, name)?.Branch ?? name[(name.IndexOf('/') + 1)..];
}
