using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

internal static class WorkingImagePreview
{
    public static Task<ImageComparison?> ReadAsync(
        RepoSession session,
        FileChangeItem change,
        DiffFile file,
        int maxBytes,
        CancellationToken cancellationToken) =>
        ImagePreviewReader.ReadAsync(
            session.Runner,
            session.RepoPath,
            file,
            newRevision: string.Empty,
            workingPath: change.IsStaged ? null : Path.Combine(session.RepoPath, change.Path),
            maxBytes,
            cancellationToken);

    /// <summary>
    /// For a selection of several files. On a read error the file shows as text, and that read reports it.
    /// </summary>
    public static async Task<ImageComparison?> TryReadAsync(
        RepoSession session,
        FileChangeItem change,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        if (change.Status == FileChangeStatus.Unmerged || !ImagePreviewReader.IsImagePath(change.Path))
        {
            return null;
        }

        try
        {
            if (!change.IsStaged && change.Status == FileChangeStatus.Untracked)
            {
                return await ImagePreviewReader.ReadNewFileAsync(
                    Path.Combine(session.RepoPath, change.Path), maxBytes, cancellationToken);
            }

            var files = await session.ReadWorkingDiffAsync(
                change.Path, change.IsStaged, change.OldPath, DiffWhitespace.Exact, DiffParser.MaxFileDiffBytes, cancellationToken);
            return DiffChoice.ForPath(files, change.Path) is { } file
                ? await ReadAsync(session, change, file, maxBytes, cancellationToken)
                : null;
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
