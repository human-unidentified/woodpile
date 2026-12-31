using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Syntax;

/// <summary>The old and the new side of one file of a diff. A null side gets no colors.</summary>
public sealed record SyntaxFileSource(SyntaxSide? Old, SyntaxSide? New)
{
    /// <summary>For a diff between two commits, or between a commit and the index.</summary>
    public static SyntaxFileSource? FromBlobs(DiffFile? file) =>
        file is null || file.IsBinary || file.IsTooLarge ? null : new SyntaxFileSource(OldBlob(file), NewBlob(file));

    /// <summary>For a diff of the Changes view. The new side of an unstaged change is the file on disk.</summary>
    public static SyntaxFileSource? FromChange(DiffFile file, bool staged, string repoPath)
    {
        if (staged || file.IsBinary)
        {
            return FromBlobs(file);
        }

        // Git gives no new id for a symbolic link or a submodule, so these get no colors from disk.
        var onDisk = file.IsDeletedFile || file.NewBlobId is null
            ? null
            : new SyntaxSide(file.NewPath, BlobId: null, Path.Combine(repoPath, file.NewPath));
        return new SyntaxFileSource(OldBlob(file), onDisk);
    }

    public static SyntaxFileSource Untracked(string repoPath, string path) =>
        new(Old: null, new SyntaxSide(path, BlobId: null, Path.Combine(repoPath, path)));

    private static SyntaxSide? OldBlob(DiffFile file) =>
        file.OldBlobId is { } id ? new SyntaxSide(file.OldPath, id, DiskPath: null) : null;

    private static SyntaxSide? NewBlob(DiffFile file) =>
        file.NewBlobId is { } id ? new SyntaxSide(file.NewPath, id, DiskPath: null) : null;
}
