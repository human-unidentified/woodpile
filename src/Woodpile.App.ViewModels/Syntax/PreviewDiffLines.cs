using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Syntax;

/// <summary>The lines of a diff in its own window, with the source of the colors of each file.</summary>
public static class PreviewDiffLines
{
    /// <param name="emptyText">The only line when the diff has no file.</param>
    /// <param name="nameOneFile">A diff of one file has a header row only when the window does not name the file.</param>
    /// <param name="exactFiles">The same diff with no ignore option, when <paramref name="files"/> has one.</param>
    public static (IReadOnlyList<DiffLine> Lines, IReadOnlyList<SyntaxFileSource?> Files, string? HiddenNotice) Build(
        IReadOnlyList<DiffFile> files,
        string emptyText,
        bool nameOneFile,
        IReadOnlyList<DiffFile>? exactFiles = null)
    {
        var lines = new List<DiffLine>();
        var sources = new List<SyntaxFileSource?>();
        var pairs = exactFiles is null ? [.. files.Select(file => (File: file, Hidden: false))] : Pair(files, exactFiles);
        foreach (var (file, hidden) in pairs)
        {
            // The colors go by the file headers, so each file of several has one.
            if (nameOneFile || pairs.Count > 1)
            {
                lines.Add(new DiffLine(DiffLineKind.FileHeader, null, null, DisplayPath(file)));
            }

            sources.Add(SyntaxFileSource.FromBlobs(file));
            if (file.IsBinary)
            {
                lines.Add(new DiffLine(DiffLineKind.Message, null, null, "Binary file"));
            }
            else if (hidden)
            {
                if (file.IsRenamed)
                {
                    lines.Add(WhitespaceDiff.RenamedLine(file.OldPath, hidden: true));
                }

                lines.Add(WhitespaceDiff.HiddenLine(file));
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
            lines.Add(new DiffLine(DiffLineKind.Message, null, null, emptyText));
        }

        // The exact diff is larger, so its read can stop before the other one does.
        if (exactFiles?.Any(file => file.IsTooLarge) == true && !lines.Any(LargeDiffState.IsLargeLine))
        {
            lines.Add(new DiffLine(DiffLineKind.Message, null, null, LargeDiffState.Message));
        }

        var hiddenFiles = pairs.Where(pair => pair.Hidden).Select(pair => pair.File).ToList();
        var hiddenNotice = hiddenFiles.Count == 0 ? null
            : pairs.Count == 1 ? WhitespaceDiff.NoticeFor(hiddenFiles[0])
            : WhitespaceDiff.SomeHiddenNotice;
        return (lines, sources, hiddenNotice);
    }

    private static List<(DiffFile File, bool Hidden)> Pair(IReadOnlyList<DiffFile> files, IReadOnlyList<DiffFile> exactFiles)
    {
        var visible = files.ToDictionary(file => (file.OldPath, file.NewPath));
        var pairs = new List<(DiffFile File, bool Hidden)>();
        foreach (var exact in exactFiles)
        {
            visible.Remove((exact.OldPath, exact.NewPath), out var shown);
            pairs.Add((shown ?? exact, WhitespaceDiff.Hides(shown, exact)));
        }

        pairs.AddRange(files.Where(file => visible.ContainsKey((file.OldPath, file.NewPath))).Select(file => (file, false)));
        return pairs;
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
