using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Syntax;

/// <summary>The lines of a diff in its own window, with the source of the colors of each file.</summary>
public static class PreviewDiffLines
{
    /// <param name="emptyText">The only line when the diff has no file.</param>
    /// <param name="nameOneFile">A diff of one file has a header row only when the window does not name the file.</param>
    public static (IReadOnlyList<DiffLine> Lines, IReadOnlyList<SyntaxFileSource?> Files) Build(
        IReadOnlyList<DiffFile> files,
        string emptyText,
        bool nameOneFile)
    {
        var lines = new List<DiffLine>();
        var sources = new List<SyntaxFileSource?>();
        foreach (var file in files)
        {
            // The colors go by the file headers, so each file of several has one.
            if (nameOneFile || files.Count > 1)
            {
                lines.Add(new DiffLine(DiffLineKind.FileHeader, null, null, DisplayPath(file)));
            }

            sources.Add(SyntaxFileSource.FromBlobs(file));
            if (file.IsBinary)
            {
                lines.Add(new DiffLine(DiffLineKind.Message, null, null, "Binary file"));
            }
            else if (file.IsTooLarge)
            {
                lines.Add(new DiffLine(DiffLineKind.Message, null, null, LargeDiffState.Message));
                if (nameOneFile)
                {
                    lines.Add(new DiffLine(DiffLineKind.Message, null, null, LargeDiffState.RestNotShownMessage));
                }
            }
            else if (file.IsRenamed && file.Hunks.Count == 0)
            {
                lines.Add(new DiffLine(DiffLineKind.Context, null, null, $"Renamed from {file.OldPath}. No content changes."));
            }
            else
            {
                lines.AddRange(file.Hunks.SelectMany(hunk => hunk.Lines));
            }
        }

        if (lines.Count == 0)
        {
            lines.Add(new DiffLine(DiffLineKind.Context, null, null, emptyText));
        }

        return (lines, sources);
    }

    private static string DisplayPath(DiffFile file)
    {
        // A deleted file has no new path.
        if (file.NewPath.Length == 0)
        {
            return file.OldPath;
        }

        return file.IsRenamed ? $"{file.OldPath} -> {file.NewPath}" : file.NewPath;
    }
}
