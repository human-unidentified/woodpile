using System.Globalization;
using System.Text;
using Woodpile.App.Highlighting;
using Woodpile.App.Highlighting.TextMate;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels.Syntax;

public sealed class SyntaxLoader(ISyntaxHighlighter highlighter, ISyntaxThemes themes, SyntaxCache cache) : ISyntaxLoader
{
    private const int SmallFileBytes = 256 * 1024;

    // The colors of a larger file take longer than a diff can wait for them.
    private const int LargeFileBytes = 1024 * 1024;

    private static readonly TimeSpan LockedFileWait = TimeSpan.FromMilliseconds(200);

    public SyntaxColorScheme Scheme { get; } = new(themes);

    public int MaxFileBytes
    {
        get => highlighter.MaxFileBytes;
        set
        {
            if (value != highlighter.MaxFileBytes)
            {
                highlighter.MaxFileBytes = value;

                // "Too large" and "too many lines" of the old size can be wrong now.
                cache.Clear();
            }
        }
    }

    public void ClearCache() => cache.Clear();

    /// <summary>Runs before the second and last try to read a locked file. A test frees the file here.</summary>
    internal Func<CancellationToken, Task> WaitForLockedFile { get; init; } =
        token => Task.Delay(LockedFileWait, token);

    public static SyntaxLoader Create(Action<string> warn) =>
        new(new TextMateHighlighter(warn), new TextMateThemes(warn), new SyntaxCache());

    public async Task<SyntaxFileColors> LoadAsync(
        SyntaxRepository repository,
        SyntaxFileSource source,
        int oldLines,
        int newLines,
        Action? onLargeFile = null,
        CancellationToken cancellationToken = default)
    {
        void SizeKnown(long bytes)
        {
            if (bytes > LargeFileBytes)
            {
                onLargeFile?.Invoke();
            }
        }

        // A result of one size limit must not enter the cache after the limit changed.
        var limit = MaxFileBytes;
        (SyntaxSide? Side, int Lines)[] sides = [(source.Old, oldLines), (source.New, newLines)];
        var colors = new SyntaxSideColors?[sides.Length];
        var blobs = new List<(int Index, string Id, string Language)>();
        for (var i = 0; i < sides.Length; i++)
        {
            var (side, lines) = sides[i];

            // The language comes first: a file with no grammar starts no git process.
            if (side is null || lines <= 0 || highlighter.LanguageOf(side.Path) is not { } language)
            {
                continue;
            }

            if (side.BlobId is { } id)
            {
                if (cache.Find(id, language, lines) is { } entry)
                {
                    colors[i] = entry.Colors;
                }
                else
                {
                    blobs.Add((i, id, language));
                }
            }
            else if (side.DiskPath is { } diskPath)
            {
                colors[i] = await LoadFromDiskAsync(
                    side.Path, diskPath, language, lines, limit, SizeKnown, cancellationToken).ConfigureAwait(false);
            }
        }

        if (blobs.Count > 0)
        {
            var contents = await new BlobReader(repository.Runner)
                .ReadAsync(repository.Path, blobs.Select(blob => blob.Id).ToList(), limit, SizeKnown, cancellationToken)
                .ConfigureAwait(false);
            for (var i = 0; i < blobs.Count; i++)
            {
                var (index, id, language) = blobs[i];
                var lines = sides[index].Lines;
                if (contents[i].Content is { } bytes)
                {
                    colors[index] = Parse(sides[index].Side!.Path, language, id, bytes, lines, limit, cancellationToken);
                }
                else if (contents[i].IsTooLarge)
                {
                    Remember(limit, id, language, new SyntaxCache.Entry(null, lines, WholeFile: true));
                }
            }
        }

        return new SyntaxFileColors(colors[0], colors[1]);
    }

    private async Task<SyntaxSideColors?> LoadFromDiskAsync(
        string path,
        string diskPath,
        string language,
        int lines,
        int limit,
        Action<long> sizeKnown,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var file = await ReadFileAsync(diskPath, language, lines, limit, sizeKnown, cancellationToken)
                    .ConfigureAwait(false);
                return file.Bytes is { } bytes
                    ? Parse(path, language, file.ContentId, bytes, lines, limit, cancellationToken)
                    : file.Cached;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // An editor or a virus scanner can lock a file for a moment.
                if (attempt > 1)
                {
                    return null;
                }

                await WaitForLockedFile(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    // The file is closed again before the parse: a parse takes long, and an editor must be able to save.
    private async Task<DiskFile> ReadFileAsync(
        string diskPath,
        string language,
        int lines,
        int limit,
        Action<long> sizeKnown,
        CancellationToken cancellationToken)
    {
        // An editor or a build can have the file open for write.
        await using var stream = new FileStream(
            diskPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, useAsync: true);

        // Read the length once: another process can make the file grow.
        var length = stream.Length;
        if (length > limit)
        {
            return default;
        }

        // The size and the write time say that it is the same file, so it is not read again. Git trusts them too.
        var written = File.GetLastWriteTimeUtc(stream.SafeFileHandle).Ticks;
        var contentId = string.Create(CultureInfo.InvariantCulture, $"disk:{diskPath}|{length}|{written}");
        if (cache.Find(contentId, language, lines) is { } entry)
        {
            return new DiskFile(contentId, Bytes: null, entry.Colors);
        }

        sizeKnown(length);

        var bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
        return new DiskFile(contentId, bytes, Cached: null);
    }

    private SyntaxSideColors? Parse(
        string path,
        string language,
        string contentId,
        byte[] bytes,
        int lines,
        int limit,
        CancellationToken cancellationToken)
    {
        if (bytes.AsSpan().Contains((byte)0))
        {
            Remember(limit, contentId, language, new SyntaxCache.Entry(null, lines, WholeFile: true));
            return null;
        }

        // GetString keeps the byte order mark, as the diff does.
        var all = SourceLines.Split(Encoding.UTF8.GetString(bytes));

        // A small file is parsed to its end. When the diff grows by a line, the unchanged side needs no new parse.
        var count = bytes.Length <= SmallFileBytes ? all.Count : Math.Min(lines, all.Count);
        var parsed = count == all.Count ? all : all.Take(count).ToArray();
        var file = highlighter.Highlight(path, parsed, cancellationToken);
        var colors = file.LineCount == 0 ? null : Colors(parsed, file);

        // A time limit can stop the parse before the last shown line. The next time can give more colors.
        var plain = ReferenceEquals(file, HighlightedFile.Plain);
        if (plain || file.LineCount >= Math.Min(lines, all.Count))
        {
            var known = plain ? count : file.LineCount;
            Remember(limit, contentId, language, new SyntaxCache.Entry(colors, known, WholeFile: known == all.Count));
        }

        return colors;
    }

    private void Remember(int limit, string contentId, string language, SyntaxCache.Entry entry)
    {
        if (limit == MaxFileBytes)
        {
            cache.Add(contentId, language, entry);
        }
    }

    // The colors of both looks are made here, so the first draw does not wait for them.
    private SyntaxSideColors Colors(IReadOnlyList<string> lines, HighlightedFile file)
    {
        var colors = new SyntaxSideColors(lines, file);
        colors.Palette(Scheme.Theme(isDark: false));
        colors.Palette(Scheme.Theme(isDark: true));
        return colors;
    }

    // No bytes: the colors come from the cache, or the file gets none.
    private readonly record struct DiskFile(string ContentId, byte[]? Bytes, SyntaxSideColors? Cached);
}
