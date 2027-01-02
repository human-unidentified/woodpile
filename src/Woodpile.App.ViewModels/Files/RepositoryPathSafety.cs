using Woodpile.Platform.Text;

namespace Woodpile.App.ViewModels;

/// <summary>Checks repository-relative paths and chosen save paths before Woodpile touches the disk.</summary>
public static class RepositoryPathSafety
{
    public const string OutsideRepositoryReason = "The path leaves the repository folder.";
    public const string InvalidPathReason = "The path is not a repository-relative file path.";
    public const string LinkInPathReason = "The path contains a symbolic link or junction.";
    public const string MissingFileReason = "The file does not exist in the working tree.";
    public const string FolderNotFileReason = "This path is a folder or a submodule, not a file.";
    public const string SubmoduleReason = "Paths inside a submodule are not working files of this repository.";
    public const string RepositoryFolderReason = "The repository folder is not available.";
    public const string NotRegularFileReason = "This path is not a regular file.";
    public const string DestinationNotRegularReason = "The destination is not a regular file.";

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static bool IsValidGitPath(string? gitPath)
    {
        if (string.IsNullOrEmpty(gitPath) || gitPath.Contains('\0') || gitPath.Contains('\\')
            || gitPath.StartsWith('/') || Path.IsPathRooted(gitPath) || gitPath.Contains(':'))
        {
            return false;
        }

        var segments = gitPath.Split('/');
        foreach (var segment in segments)
        {
            if (segment.Length == 0 || segment is "." or ".."
                || string.Equals(segment, ".git", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks that <paramref name="path"/> and every existing ancestor up to the filesystem root is a real directory.</summary>
    public static WorkingFileCheck CheckExistingDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return WorkingFileCheck.Fail(InvalidPathReason);
        }

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return WorkingFileCheck.Fail(InvalidPathReason);
        }

        if (!ValidateDirectoryChain(full, out var isLink))
        {
            return WorkingFileCheck.Fail(isLink ? LinkInPathReason : "The folder does not exist.");
        }

        return WorkingFileCheck.Ok(Path.TrimEndingDirectorySeparator(full));
    }

    public static WorkingFileCheck CheckWorkingFile(string repoPath, string? gitPath)
    {
        if (!IsValidGitPath(gitPath))
        {
            return WorkingFileCheck.Fail(InvalidPathReason);
        }

        string root;
        string full;
        try
        {
            root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repoPath));
            var segments = gitPath!.Split('/');
            full = Path.GetFullPath(Path.Combine([root, .. segments]));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return WorkingFileCheck.Fail(InvalidPathReason);
        }

        if (!ValidateDirectoryChain(root, out var rootIsLink))
        {
            return WorkingFileCheck.Fail(rootIsLink ? LinkInPathReason : RepositoryFolderReason);
        }

        var rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        if (!full.StartsWith(rootWithSeparator, PathComparison))
        {
            return WorkingFileCheck.Fail(OutsideRepositoryReason);
        }

        var parts = gitPath.Split('/');
        var current = root;
        for (var i = 0; i < parts.Length; i++)
        {
            current = Path.Combine(current, parts[i]);
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(current);
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                if (IsLinkTarget(current))
                {
                    return WorkingFileCheck.Fail(LinkInPathReason);
                }

                return WorkingFileCheck.Fail(MissingFileReason);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return WorkingFileCheck.Fail(MissingFileReason);
            }

            if (IsLink(attributes, current))
            {
                return WorkingFileCheck.Fail(LinkInPathReason);
            }

            var isLast = i == parts.Length - 1;
            if (!isLast && !attributes.HasFlag(FileAttributes.Directory))
            {
                return WorkingFileCheck.Fail(MissingFileReason);
            }

            if (attributes.HasFlag(FileAttributes.Directory)
                && (Directory.Exists(Path.Combine(current, ".git")) || File.Exists(Path.Combine(current, ".git"))))
            {
                return WorkingFileCheck.Fail(SubmoduleReason);
            }

            if (isLast && attributes.HasFlag(FileAttributes.Directory))
            {
                return WorkingFileCheck.Fail(FolderNotFileReason);
            }

            if (isLast && !FileEntryClassifier.IsRegularFile(current))
            {
                return WorkingFileCheck.Fail(NotRegularFileReason);
            }
        }

        return WorkingFileCheck.Ok(full);
    }

    public static SaveTargetCheck CheckSaveTarget(string? targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath) || targetPath.Contains('\0'))
        {
            return SaveTargetCheck.Invalid(InvalidPathReason);
        }

        string full;
        string root;
        try
        {
            root = Path.GetPathRoot(Path.GetFullPath(targetPath)) ?? string.Empty;
            full = Path.GetFullPath(targetPath);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return SaveTargetCheck.Invalid("The destination path is not valid.");
        }

        if (full.Length <= root.Length || full.EndsWith(Path.DirectorySeparatorChar) || full.EndsWith(Path.AltDirectorySeparatorChar))
        {
            return SaveTargetCheck.Invalid("Choose a file name for the destination.");
        }

        var fileName = Path.GetFileName(full);
        if (fileName.Length == 0 || fileName is "." or ".."
            || fileName.Any(character => character < 32 || Path.GetInvalidFileNameChars().Contains(character)))
        {
            return SaveTargetCheck.Invalid("The destination file name is not valid.");
        }

        var parent = Path.GetDirectoryName(full);
        if (string.IsNullOrEmpty(parent))
        {
            return SaveTargetCheck.Invalid("The destination folder is not available.");
        }

        if (!ValidateDirectoryChain(parent, out var parentIsLink))
        {
            return SaveTargetCheck.Invalid(parentIsLink ? LinkInPathReason : "The destination folder does not exist.");
        }

        try
        {
            var attributes = File.GetAttributes(full);
            if (IsLink(attributes, full))
            {
                return SaveTargetCheck.Invalid("The destination is a symbolic link or junction.");
            }

            if (attributes.HasFlag(FileAttributes.Directory))
            {
                return SaveTargetCheck.Invalid("The destination is a folder. Choose a file name.");
            }

            if (!FileEntryClassifier.IsRegularFile(full))
            {
                return SaveTargetCheck.Invalid(DestinationNotRegularReason);
            }

            return new SaveTargetCheck(true, null, full, true, ReadIdentity(full));
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            if (IsLinkTarget(full))
            {
                return SaveTargetCheck.Invalid("The destination is a symbolic link or junction.");
            }

            return new SaveTargetCheck(true, null, full, false, null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return SaveTargetCheck.Invalid("The destination is not available.");
        }
    }

    public static SaveTargetIdentity? ReadIdentity(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return new SaveTargetIdentity(info.Length, info.LastWriteTimeUtc, info.CreationTimeUtc);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static bool ValidateDirectoryChain(string directory, out bool isLink)
    {
        isLink = false;
        string current;
        try
        {
            current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        while (current.Length > 0)
        {
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(current);
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                isLink = IsLinkTarget(current);
                return false;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return false;
            }

            if (IsLink(attributes, current))
            {
                isLink = true;
                return false;
            }

            if (!attributes.HasFlag(FileAttributes.Directory))
            {
                return false;
            }

            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || PathText.Same(parent, current))
            {
                break;
            }

            current = Path.TrimEndingDirectorySeparator(parent);
        }

        return true;
    }

    public static bool IsLinkOrReparse(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            return IsLink(attributes, path);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return IsLinkTarget(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return true;
        }
    }

    public static bool IsLinkTarget(string path)
    {
        try
        {
            if (new FileInfo(path).LinkTarget is not null)
            {
                return true;
            }

            return new DirectoryInfo(path).LinkTarget is not null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private static bool IsLink(FileAttributes attributes, string path)
    {
        if (attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return true;
        }

        try
        {
            return attributes.HasFlag(FileAttributes.Directory)
                ? new DirectoryInfo(path).LinkTarget is not null
                : new FileInfo(path).LinkTarget is not null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return true;
        }
    }
}
