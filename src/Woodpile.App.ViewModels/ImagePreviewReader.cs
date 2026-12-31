using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

/// <summary>Reads the bytes of the image versions that a diff shows as pictures.</summary>
internal static class ImagePreviewReader
{
    public const int MaxBytes = 20 * 1024 * 1024;

    // Several pictures at once must stay cheap.
    public const int MaxSmallBytes = 1024 * 1024;

    public const int MaxSmallImages = 20;

    public const string NotSmallMessage = "Image is too large for a preview of several files. Select only this file.";

    private const string GitLinkMode = "160000";

    private static readonly string[] Extensions = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".ico", ".webp"];

    public static bool IsImagePath(string path) =>
        Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <param name="newRevision">
    /// Names the new version of a rename with no content change, which has no blob ids. Empty for the index.
    /// </param>
    /// <param name="workingPath">The file on disk, when it is the new version.</param>
    /// <returns>Null when the diff of the file does not show as pictures.</returns>
    public static async Task<ImageComparison?> ReadAsync(
        GitRunner runner,
        string repoPath,
        DiffFile file,
        string newRevision,
        string? workingPath,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        var isPureRename = file is { IsRenamed: true, IsBinary: false, Hunks.Count: 0, OldBlobId: null, NewBlobId: null };
        if ((!file.IsBinary && !isPureRename)
            || file.IsSymbolicLink
            || file.IsTypeChange
            || file.OldMode == GitLinkMode
            || file.NewMode == GitLinkMode
            || !(IsImagePath(file.NewPath) || IsImagePath(file.OldPath)))
        {
            return null;
        }

        ImageSide? after = null;
        if (!file.IsDeletedFile)
        {
            after = workingPath is not null
                ? await ReadWorkingFileAsync(workingPath, maxBytes, cancellationToken)
                : await ReadBlobAsync(runner, repoPath, file.NewBlobId ?? $"{newRevision}:{file.NewPath}", maxBytes, cancellationToken);
        }

        var before = isPureRename
            ? after
            : !file.IsNewFile && file.OldBlobId is { } oldId
                ? await ReadBlobAsync(runner, repoPath, oldId, maxBytes, cancellationToken)
                : null;
        return before is null && after is null ? null : new ImageComparison(before, after);
    }

    /// <summary>A file of the working copy that git has no diff for.</summary>
    /// <returns>Null when it is not a picture, for example a Git LFS pointer.</returns>
    public static async Task<ImageComparison?> ReadNewFileAsync(string fullPath, int maxBytes, CancellationToken cancellationToken)
    {
        if (!IsImagePath(fullPath))
        {
            return null;
        }

        var side = await ReadWorkingFileAsync(fullPath, maxBytes, cancellationToken);
        return side is not null && (side.Content is not { } content || content.AsSpan().Contains((byte)0))
            ? new ImageComparison(Before: null, side)
            : null;
    }

    public static async Task<ImageSide> ReadBlobAsync(
        GitRunner runner,
        string repoPath,
        string objectName,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        var size = 0L;
        var blobs = await new BlobReader(runner).ReadAsync(
            repoPath, [objectName], maxBytes, known => size = known, cancellationToken);
        // A missing object, for example in a partial clone, gives an empty picture that cannot be shown.
        return blobs[0].IsTooLarge ? new ImageSide(null, size) : new ImageSide(blobs[0].Content ?? [], size);
    }

    // Null for a missing file and for a link: its target can be outside of the repository.
    private static async Task<ImageSide?> ReadWorkingFileAsync(string fullPath, int maxBytes, CancellationToken cancellationToken)
    {
        var info = new FileInfo(fullPath);
        if (!info.Exists || info.LinkTarget is not null)
        {
            return null;
        }

        await using var stream = new FileStream(
            fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, useAsync: true);
        var length = stream.Length;
        if (length > maxBytes)
        {
            return new ImageSide(null, length);
        }

        var content = new byte[length];
        await stream.ReadExactlyAsync(content, cancellationToken);
        return new ImageSide(content, length);
    }
}
