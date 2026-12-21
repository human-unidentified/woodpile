using System.Runtime.CompilerServices;
using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

public sealed class BlameOps
{
    public const int MaxLines = 100_000;
    public const int MaxBytes = 10 * 1024 * 1024;

    // Git treats a file as binary when it finds a NUL byte in the first 8000 bytes.
    private const int BinarySniffLength = 8000;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly GitOptions ReadOptions = new() { BackgroundRead = true };

    private readonly GitRunner _runner;

    public BlameOps(GitRunner runner)
    {
        _runner = runner;
    }

    /// <summary>
    /// Reads the file text. <paramref name="sha"/> is a commit, <c>null</c> means the file on disk.
    /// <paramref name="path"/> is the path as it was in that commit. A file on disk that is too large
    /// is not read: its <see cref="BlameContent.LineCount"/> is 0.
    /// </summary>
    public async Task<BlameContent> ReadContentAsync(
        string repoPath,
        string? sha,
        string path,
        bool allowLarge = false,
        CancellationToken cancellationToken = default)
    {
        string text;
        if (sha is null)
        {
            var fullPath = Path.Combine(repoPath, path);
            if (!allowLarge && new FileInfo(fullPath).Length > MaxBytes)
            {
                return new BlameContent(BlameContentKind.TooLarge, [], 0);
            }

            var bytes = await File.ReadAllBytesAsync(fullPath, cancellationToken).ConfigureAwait(false);
            text = Utf8.GetString(bytes);
        }
        else
        {
            var result = await _runner
                .RunAsync(repoPath, ["cat-file", "blob", $"{sha}:{path}"], ReadOptions, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            text = result.StandardOutput;
        }

        return Classify(text, allowLarge);
    }

    /// <summary>
    /// Streams the entries of <c>git blame --incremental</c> in the order git finds them: newer commits first.
    /// A git failure, such as a missing <c>blame.ignoreRevsFile</c>, raises <see cref="GitException"/>.
    /// </summary>
    public async IAsyncEnumerable<BlameEntry> StreamAsync(
        string repoPath,
        string? sha,
        string path,
        BlameOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var parser = new BlameParser();
        var arguments = BuildArguments("--incremental", sha, path, options ?? BlameOptions.Default);
        await foreach (var line in _runner
            .StreamAsync(repoPath, arguments, '\n', ReadOptions, cancellationToken)
            .ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (parser.FeedIncremental(line) is { } entry)
            {
                yield return entry;
            }
        }
    }

    /// <summary>
    /// Slow path for files where git changes the text (filters, textconv): <c>--porcelain</c> returns
    /// the lines that git annotated, so the line counts always match.
    /// </summary>
    public async Task<BlamePorcelainResult> ReadPorcelainAsync(
        string repoPath,
        string? sha,
        string path,
        BlameOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var arguments = BuildArguments("--porcelain", sha, path, options ?? BlameOptions.Default);
        var result = await _runner
            .RunAsync(repoPath, arguments, ReadOptions, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return BlameParser.ParsePorcelain(result.StandardOutput.Split('\n'));
    }

    private static List<string> BuildArguments(string format, string? sha, string path, BlameOptions options)
    {
        var arguments = new List<string> { "blame", format, "--encoding=UTF-8" };
        if (options.IgnoreWhitespace)
        {
            arguments.Add("-w");
        }

        if (options.DetectMovedLines)
        {
            arguments.Add("-M");
        }

        if (options.DisableIgnoreRevsFile)
        {
            arguments.Add("--ignore-revs-file");
            arguments.Add(string.Empty);
        }

        if (sha is not null)
        {
            arguments.Add(sha);
        }

        arguments.Add("--");
        arguments.Add(path);
        return arguments;
    }

    private static BlameContent Classify(string text, bool allowLarge)
    {
        if (text.Length == 0)
        {
            return BlameContent.Empty;
        }

        if (text.AsSpan(0, Math.Min(text.Length, BinarySniffLength)).Contains('\0'))
        {
            return BlameContent.Binary;
        }

        var lines = text.Split('\n');
        var lineCount = text[^1] == '\n' ? lines.Length - 1 : lines.Length;
        if (!allowLarge && (text.Length > MaxBytes || lineCount > MaxLines))
        {
            return new BlameContent(BlameContentKind.TooLarge, [], lineCount);
        }

        return new BlameContent(BlameContentKind.Text, lineCount == lines.Length ? lines : lines[..lineCount], lineCount);
    }
}
