namespace Woodpile.Git.Ops;

/// <summary>Enough of a change to see, without a git process, that its diff can be different.</summary>
/// <param name="Version">HEAD and the index, from the status.</param>
/// <param name="File">The file on disk. Null for a staged change, a folder and a missing file.</param>
/// <param name="Folder">The checked out commit of a submodule, or the target of a link to a folder.</param>
/// <param name="IsSettled">False when a later change can leave all these values the same.</param>
public readonly record struct ChangeStamp(string? Version, FileStamp? File, string? Folder, bool IsSettled)
{
    // FAT keeps times in steps of two seconds, other file systems in steps of a few milliseconds.
    private static readonly TimeSpan CoarseStep = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan FineStep = TimeSpan.FromMilliseconds(50);

    /// <summary>Take it before the read of the content. A write during the read then gives another stamp.</summary>
    /// <param name="followsLink">The reader shows the target of a link, not the link.</param>
    public static ChangeStamp Read(string fullPath, string? version, bool isStaged, bool followsLink)
    {
        if (isStaged)
        {
            return new ChangeStamp(version, null, null, IsSettled: true);
        }

        try
        {
            var file = new FileInfo(fullPath);
            if (file.Exists)
            {
                var stamp = new FileStamp(file.Length, file.LastWriteTimeUtc);
                var isLink = followsLink && file.Attributes.HasFlag(FileAttributes.ReparsePoint);
                return new ChangeStamp(version, stamp, null, !isLink && !CanHideWrite(stamp.WrittenUtc));
            }

            if (!Directory.Exists(fullPath))
            {
                return new ChangeStamp(version, null, null, IsSettled: true);
            }

            var folder = new DirectoryInfo(fullPath).LinkTarget ?? ReadCheckedOutCommit(fullPath);
            return new ChangeStamp(version, null, folder, IsSettled: folder is not null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new ChangeStamp(version, null, null, IsSettled: false);
        }
    }

    public bool IsSameAs(ChangeStamp later) =>
        IsSettled && Version == later.Version && File == later.File && Folder == later.Folder;

    // A write in the same clock step as the last one keeps the time.
    private static bool CanHideWrite(DateTime written)
    {
        var step = written.Ticks % TimeSpan.TicksPerSecond == 0 ? CoarseStep : FineStep;
        return (DateTime.UtcNow - written).Duration() < step;
    }

    // Null when the commit is in a place that this method does not read.
    private static string? ReadCheckedOutCommit(string folder)
    {
        var gitDir = Path.Combine(folder, ".git");
        if (System.IO.File.Exists(gitDir))
        {
            const string prefix = "gitdir:";
            var link = System.IO.File.ReadAllText(gitDir);
            if (!link.StartsWith(prefix, StringComparison.Ordinal))
            {
                return null;
            }

            gitDir = Path.GetFullPath(Path.Combine(folder, link[prefix.Length..].Trim()));
        }
        else if (!Directory.Exists(gitDir))
        {
            return string.Empty;
        }

        if (System.IO.File.Exists(Path.Combine(gitDir, "commondir")) || Directory.Exists(Path.Combine(gitDir, "reftable")))
        {
            return null;
        }

        const string reference = "ref: ";
        var head = System.IO.File.ReadAllText(Path.Combine(gitDir, "HEAD")).Trim();
        if (!head.StartsWith(reference, StringComparison.Ordinal))
        {
            return head;
        }

        var branch = Path.Combine(gitDir, head[reference.Length..]);
        if (System.IO.File.Exists(branch))
        {
            return $"{head} {System.IO.File.ReadAllText(branch).Trim()}";
        }

        var packed = new FileInfo(Path.Combine(gitDir, "packed-refs"));
        return packed.Exists ? $"{head} {packed.Length} {packed.LastWriteTimeUtc.Ticks}" : head;
    }
}
