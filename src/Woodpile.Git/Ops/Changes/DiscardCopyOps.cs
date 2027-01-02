using Woodpile.Platform.Shell;

namespace Woodpile.Git.Ops;

/// <summary>Lists, restores and deletes the copies of <see cref="WorktreeFileCopy"/> that stayed in the git folder.</summary>
public static class DiscardCopyOps
{
    internal const string FolderPrefix = "woodpile-discard-";

    // A file next to the folder of the copy. A running discard holds it open, and it names the path of the file.
    internal const string NoteSuffix = ".path";

    public static IReadOnlyList<DiscardCopy> Read(string gitDir)
    {
        var copies = new List<DiscardCopy>();
        try
        {
            foreach (var folder in Directory.EnumerateDirectories(gitDir, FolderPrefix + "*"))
            {
                ReadFolder(folder, copies);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }

        return copies.OrderByDescending(copy => copy.CreatedAt).ToList();
    }

    public static DiscardCopyState ReadState(string repoPath, DiscardCopy copy)
    {
        if (copy.IsLink || copy.RelativePath is null)
        {
            return DiscardCopyState.Unknown;
        }

        var path = DiscardOps.ToFullPath(repoPath, copy.RelativePath);
        try
        {
            if (new FileInfo(path).LinkTarget is not null || Directory.Exists(path))
            {
                return DiscardCopyState.Unknown;
            }

            return !File.Exists(path) ? DiscardCopyState.Missing
                : WorktreeFileCopy.HasSameBytes(path, copy.CopyPath) ? DiscardCopyState.Same
                : DiscardCopyState.Different;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // One bad copy must not hide the list.
            return DiscardCopyState.Unknown;
        }
    }

    /// <summary>
    /// Writes the copy to its path. It never writes over anything: when something is there, the file gets a new name.
    /// The copy stays.
    /// </summary>
    /// <returns>The written file, relative to the repository.</returns>
    public static string Restore(string repoPath, DiscardCopy copy)
    {
        if (copy.IsLink)
        {
            throw new InvalidOperationException("This copy holds the target of a symbolic link. It cannot be restored as a file.");
        }

        // A legacy copy has only the file name, so it goes to the repository folder.
        var segments = copy.Name.Split('/');
        var folder = repoPath;
        foreach (var segment in segments[..^1])
        {
            folder = Path.Combine(folder, segment);
            if (new FileInfo(folder).LinkTarget is not null || File.Exists(folder))
            {
                throw new InvalidOperationException($"'{folder}' is not a folder. Move it, then restore again.");
            }
        }

        Directory.CreateDirectory(folder);
        var target = FreePath(folder, segments[^1]);
        File.Copy(copy.CopyPath, target, overwrite: false);
        return Path.GetRelativePath(repoPath, target).Replace(Path.DirectorySeparatorChar, '/');
    }

    /// <summary>Moves the copy to the bin.</summary>
    public static void Delete(DiscardCopy copy, IPlatformShell shell)
    {
        shell.DeleteToRecycleBin(copy.CopyPath);
        var folder = Path.GetDirectoryName(copy.CopyPath)!;
        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
        {
            Directory.Delete(folder);
            File.Delete(folder + NoteSuffix);
        }
    }

    private static void ReadFolder(string folder, List<DiscardCopy> copies)
    {
        try
        {
            if (new DirectoryInfo(folder).LinkTarget is not null)
            {
                return;
            }

            // The note comes first: a discard deletes it last, so a folder without one has no running discard.
            var (relativePath, isLink) = ReadNote(folder + NoteSuffix);
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
            {
                if (file.LinkTarget is null)
                {
                    copies.Add(new DiscardCopy(file.FullName, relativePath, isLink, Directory.GetLastWriteTime(folder)));
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A running discard holds the note.
        }
    }

    private static (string? RelativePath, bool IsLink) ReadNote(string notePath)
    {
        if (!File.Exists(notePath))
        {
            return (null, false);
        }

        using var stream = new FileStream(notePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new StreamReader(stream);
        var isLink = reader.ReadLine() == "link";
        var path = reader.ReadToEnd();
        return (IsInsideRepository(path) ? path : null, isLink);
    }

    // The git folder can come from an archive of another person.
    private static bool IsInsideRepository(string path) =>
        path.Split('/').All(segment => segment is not ("" or "." or "..")
            && segment.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
            && !segment.Equals(".git", StringComparison.OrdinalIgnoreCase)
            && !(OperatingSystem.IsWindows() && IsAnotherNameOnWindows(segment)));

    /// <summary>The first of the paths that Windows opens as another file, or null. Always null on other systems.</summary>
    internal static string? FindAnotherNameOnWindows(IEnumerable<string> paths) =>
        OperatingSystem.IsWindows()
            ? paths.FirstOrDefault(path => path.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(IsAnotherNameOnWindows))
            : null;

    // Windows drops a dot or a space at the end, reads some names as devices, and "git~1" is the short name of ".git".
    internal static bool IsAnotherNameOnWindows(string segment) =>
        segment[^1] is '.' or ' '
        || Path.GetFullPath(segment, @"C:\r") != @"C:\r\" + segment
        || segment.Equals("git~1", StringComparison.OrdinalIgnoreCase);

    private static string FreePath(string folder, string name)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        if (stem.Length == 0)
        {
            (stem, extension) = (name, string.Empty);
        }

        var path = Path.Combine(folder, name);
        for (var number = 1; Path.Exists(path) || new FileInfo(path).LinkTarget is not null; number++)
        {
            path = Path.Combine(folder, number == 1 ? $"{stem} (restored){extension}" : $"{stem} (restored {number}){extension}");
        }

        return path;
    }
}
