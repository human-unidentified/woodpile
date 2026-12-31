using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

/// <summary>Builds the multi-file diff of the History view within the UI limits.</summary>
internal static class FileHistoryDiffBuilder
{
    public const int MaxFiles = 50;
    public const int MaxLines = 20_000;
    private const string TruncationMark = "\u2026";

    public static FileHistoryDiffResult Build(
        IReadOnlyList<DiffFile> visibleFiles,
        IReadOnlyList<DiffFile>? exactFiles = null,
        bool singleFile = false)
    {
        ArgumentNullException.ThrowIfNull(visibleFiles);
        var exactMode = exactFiles is not null;
        var canonicalFiles = exactFiles ?? visibleFiles;
        var visibleQueues = exactMode ? IndexVisible(visibleFiles) : null;
        var blocks = new List<FileBlock>();
        var totalLines = 0;
        var truncated = false;
        for (var i = 0; i < canonicalFiles.Count; i++)
        {
            if (blocks.Count >= MaxFiles)
            {
                truncated = true;
                break;
            }

            var remaining = MaxLines + 1 - totalLines;
            if (remaining <= 0)
            {
                truncated = true;
                break;
            }

            var canonical = canonicalFiles[i];
            DiffFile? visible = null;
            if (exactMode)
            {
                visible = TakeVisible(visibleQueues!, canonical);
            }
            else
            {
                visible = canonical;
            }

            var block = BuildBlock(canonical, visible, exactMode, singleFile, remaining);
            blocks.Add(block);
            totalLines += block.Lines.Count;
            if (block.HadMore || totalLines > MaxLines)
            {
                truncated = true;
                break;
            }
        }

        var lines = new List<DiffLine>();
        var sources = new List<SyntaxFileSource?>();
        var hiddenFiles = new List<DiffFile>();
        var shownFiles = 0;
        var contentLimit = MaxLines - 1;
        if (!truncated)
        {
            foreach (var block in blocks)
            {
                AppendBlock(lines, sources, hiddenFiles, block, block.Lines.Count, ref shownFiles);
            }

            return new FileHistoryDiffResult(
                lines,
                sources,
                HiddenNotice(hiddenFiles, shownFiles),
                IsTruncated: false,
                shownFiles);
        }

        var remainingLines = contentLimit;
        string? cutPath = null;
        var cutInsideFile = false;
        var afterCutFiles = 0;
        string? notShownPath = null;
        var notShownFiles = 0;
        var stopped = false;
        for (var i = 0; i < blocks.Count && !stopped; i++)
        {
            var block = blocks[i];
            if (block.Lines.Count <= remainingLines)
            {
                AppendBlock(lines, sources, hiddenFiles, block, block.Lines.Count, ref shownFiles);
                remainingLines -= block.Lines.Count;
                if (block.HadMore)
                {
                    cutPath = block.Path;
                    cutInsideFile = true;
                    afterCutFiles = canonicalFiles.Count - i - 1;
                    stopped = true;
                }
            }
            else if (remainingLines > 0)
            {
                AppendBlock(lines, sources, hiddenFiles, block, remainingLines, ref shownFiles);
                remainingLines = 0;
                cutPath = block.Path;
                cutInsideFile = true;
                afterCutFiles = canonicalFiles.Count - i - 1;
                stopped = true;
            }
            else
            {
                notShownPath = canonicalFiles[i].NewPath.Length > 0
                    ? canonicalFiles[i].NewPath
                    : canonicalFiles[i].OldPath;
                notShownFiles = canonicalFiles.Count - i;
                stopped = true;
            }
        }

        if (!stopped && blocks.Count < canonicalFiles.Count)
        {
            var next = canonicalFiles[blocks.Count];
            notShownPath = next.NewPath.Length > 0 ? next.NewPath : next.OldPath;
            notShownFiles = canonicalFiles.Count - blocks.Count;
        }

        string message;
        if (cutInsideFile && cutPath is not null)
        {
            var cutDisplay = DisplayText.EscapeForDisplay(cutPath);
            message = afterCutFiles > 0
                ? $"{TruncationMark} {cutDisplay} is cut off; {MoreFiles(afterCutFiles)}"
                : $"{TruncationMark} {cutDisplay} is cut off";
        }
        else if (notShownPath is not null)
        {
            var notShownDisplay = DisplayText.EscapeForDisplay(notShownPath);
            message = notShownFiles == 1
                ? $"{TruncationMark} 1 more file not shown: {notShownDisplay}"
                : $"{TruncationMark} {notShownFiles} more files not shown, starting with {notShownDisplay}";
        }
        else
        {
            message = $"{TruncationMark} diff is cut off";
        }

        lines.Add(new DiffLine(DiffLineKind.Message, null, null, message));
        return new FileHistoryDiffResult(
            lines,
            sources,
            HiddenNotice(hiddenFiles, shownFiles),
            IsTruncated: true,
            shownFiles);
    }

    private static Dictionary<BlockKey, Queue<DiffFile>> IndexVisible(IReadOnlyList<DiffFile> visibleFiles)
    {
        var index = new Dictionary<BlockKey, Queue<DiffFile>>();
        foreach (var file in visibleFiles)
        {
            var key = Key(file);
            if (!index.TryGetValue(key, out var queue))
            {
                queue = new Queue<DiffFile>();
                index[key] = queue;
            }

            queue.Enqueue(file);
        }

        return index;
    }

    private static DiffFile? TakeVisible(Dictionary<BlockKey, Queue<DiffFile>> index, DiffFile canonical)
    {
        if (!index.TryGetValue(Key(canonical), out var queue) || queue.Count == 0)
        {
            return null;
        }

        return queue.Dequeue();
    }

    private static BlockKey Key(DiffFile file) =>
        new(
            file.OldPath,
            file.NewPath,
            file.IsNewFile,
            file.IsDeletedFile,
            file.IsBinary,
            file.IsRenamed,
            file.ChangesMode,
            file.OldMode,
            file.NewMode,
            file.IsTypeChange);

    private static void AppendBlock(
        List<DiffLine> lines,
        List<SyntaxFileSource?> sources,
        List<DiffFile> hiddenFiles,
        FileBlock block,
        int count,
        ref int shownFiles)
    {
        for (var i = 0; i < count; i++)
        {
            lines.Add(block.Lines[i]);
        }

        sources.Add(block.Source);
        shownFiles++;
        if (block.HiddenFile is not null)
        {
            hiddenFiles.Add(block.HiddenFile);
        }
    }

    private static string? HiddenNotice(List<DiffFile> hiddenFiles, int shownFiles)
    {
        if (hiddenFiles.Count == 0)
        {
            return null;
        }

        return hiddenFiles.Count == 1 && shownFiles == 1
            ? WhitespaceDiff.NoticeFor(hiddenFiles[0])
            : WhitespaceDiff.SomeHiddenNotice;
    }

    private static string MoreFiles(int count) =>
        count == 1 ? "1 more file not shown" : $"{count} more files not shown";

    private static FileBlock BuildBlock(
        DiffFile canonical,
        DiffFile? visibleBlock,
        bool exactMode,
        bool singleFile,
        int maxLines)
    {
        var hidden = exactMode && WhitespaceDiff.Hides(visibleBlock, canonical);
        var diffFile = visibleBlock ?? canonical;
        var oldPath = FirstNonEmpty(diffFile.OldPath, canonical.OldPath);
        var newPath = FirstNonEmpty(diffFile.NewPath, canonical.NewPath);
        var isRenamed = diffFile.IsRenamed
            || (oldPath.Length > 0 && newPath.Length > 0 && !string.Equals(oldPath, newPath, StringComparison.Ordinal));
        var header = isRenamed && oldPath.Length > 0 && newPath.Length > 0 && !string.Equals(oldPath, newPath, StringComparison.Ordinal)
            ? $"{DisplayText.EscapeForDisplay(oldPath)} \u2192 {DisplayText.EscapeForDisplay(newPath)}"
            : newPath.Length > 0 ? DisplayText.EscapeForDisplay(newPath) : DisplayText.EscapeForDisplay(oldPath);

        var lines = new List<DiffLine>();
        var hadMore = false;
        void Emit(DiffLine line)
        {
            if (lines.Count < maxLines)
            {
                lines.Add(line);
            }
            else
            {
                hadMore = true;
            }
        }

        Emit(new DiffLine(DiffLineKind.FileHeader, null, null, header));
        var isEmpty = false;
        var hiddenFile = hidden ? diffFile : null;
        if (diffFile.IsBinary)
        {
            Emit(new DiffLine(DiffLineKind.Message, null, null, "Binary file"));
        }
        else if (IsGitLink(diffFile))
        {
            Emit(new DiffLine(DiffLineKind.Message, null, null, "Submodule pointer changed."));
        }
        else if (diffFile.IsTooLarge && !hidden)
        {
            Emit(new DiffLine(DiffLineKind.Message, null, null, LargeDiffState.Message));
            if (!singleFile)
            {
                Emit(new DiffLine(DiffLineKind.Message, null, null, LargeDiffState.RestNotShownMessage));
            }
        }
        else if (hidden)
        {
            if (diffFile.IsRenamed)
            {
                Emit(WhitespaceDiff.RenamedLine(oldPath, hidden: true));
            }

            Emit(WhitespaceDiff.HiddenLine(diffFile));
        }
        else
        {
            var added = false;
            if (diffFile.IsRenamed && diffFile.Hunks.Count == 0)
            {
                Emit(WhitespaceDiff.RenamedLine(oldPath, hidden: false));
                added = true;
            }

            if (diffFile.ChangesMode && diffFile.Hunks.Count == 0)
            {
                Emit(ModeLine(diffFile));
                added = true;
            }

            if (!hadMore && diffFile.Hunks.Count > 0)
            {
                foreach (var hunk in diffFile.Hunks)
                {
                    foreach (var line in hunk.Lines)
                    {
                        Emit(line);
                        added = true;
                        if (hadMore)
                        {
                            break;
                        }
                    }

                    if (hadMore)
                    {
                        break;
                    }
                }
            }

            if (!added && !hadMore)
            {
                isEmpty = true;
                Emit(EmptyLine(singleFile));
            }
        }

        var source = !isEmpty
            && !diffFile.IsBinary
            && !diffFile.IsTooLarge
            && !IsGitLink(diffFile)
            && (diffFile.OldBlobId is not null || diffFile.NewBlobId is not null)
            ? SyntaxFileSource.FromBlobs(diffFile)
            : null;
        return new FileBlock(header, lines, source, hiddenFile, hadMore);
    }

    private static DiffLine EmptyLine(bool singleFile) =>
        new(
            DiffLineKind.Context,
            null,
            null,
            singleFile ? "No changes for this file." : "No changes.");

    private static DiffLine ModeLine(DiffFile file)
    {
        var text = !string.IsNullOrEmpty(file.OldMode) && !string.IsNullOrEmpty(file.NewMode)
            ? $"File mode changed: {file.OldMode} \u2192 {file.NewMode}."
            : "File mode changed.";
        return new DiffLine(DiffLineKind.Message, null, null, text);
    }

    private static bool IsGitLink(DiffFile file) =>
        file.OldMode == "160000" || file.NewMode == "160000";

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrEmpty(value))
            {
                return value;
            }
        }

        return string.Empty;
    }

    private readonly record struct BlockKey(
        string OldPath,
        string NewPath,
        bool IsNewFile,
        bool IsDeletedFile,
        bool IsBinary,
        bool IsRenamed,
        bool ChangesMode,
        string? OldMode,
        string? NewMode,
        bool IsTypeChange);

    private sealed record FileBlock(
        string Path,
        IReadOnlyList<DiffLine> Lines,
        SyntaxFileSource? Source,
        DiffFile? HiddenFile,
        bool HadMore);
}
