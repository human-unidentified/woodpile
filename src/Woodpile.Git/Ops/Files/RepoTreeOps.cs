using System.Runtime.CompilerServices;
using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

public sealed class RepoTreeOps
{
    private const int MaxLfsPointerBytes = 1024;
    private const string LfsPointerPrefix = "version https://git-lfs.github.com/spec/v1";

    private static readonly GitOptions ReadOptions = new() { BackgroundRead = true };
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly GitRunner _runner;

    public RepoTreeOps(GitRunner runner)
    {
        _runner = runner;
    }

    /// <summary>Returns the commit SHA of a branch, tag, SHA or other ref. An unknown ref raises <see cref="GitException"/>.</summary>
    public async Task<string> ResolveCommitAsync(
        string repoPath,
        string reference,
        CancellationToken cancellationToken = default)
    {
        if (reference.StartsWith("refs/", StringComparison.Ordinal)
            && reference.IndexOfAny(['^', '~', ':']) < 0
            && !reference.Contains("@{", StringComparison.Ordinal))
        {
            var exact = await _runner.RunAsync(
                repoPath, ["show-ref", "--verify", "--hash", "--", reference], ReadOptions,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            reference = exact.StandardOutput.Trim();
        }

        var result = await _runner
            .RunAsync(
                repoPath,
                ["rev-parse", "--verify", "--end-of-options", $"{reference}^{{commit}}"],
                ReadOptions,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return result.StandardOutput.Trim();
    }

    /// <summary>Returns the root tree oid of a commit. The commit must resolve to a commit object.</summary>
    public async Task<string> ResolveTreeAsync(
        string repoPath,
        string commitSha,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner
            .RunAsync(
                repoPath,
                ["rev-parse", "--verify", "--end-of-options", $"{commitSha}^{{tree}}"],
                ReadOptions,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return result.StandardOutput.Trim();
    }

    public async Task<int> ReadObjectIdLengthAsync(string repoPath, CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath, ["rev-parse", "--show-object-format"], ReadOptions, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return result.StandardOutput.Trim() switch
        {
            "sha1" => 40,
            "sha256" => 64,
            _ => throw new InvalidDataException("Git returned an unsupported object format."),
        };
    }

    public async Task<bool> HasObjectPrefixAsync(string repoPath, string prefix, CancellationToken cancellationToken = default)
    {
        var found = false;
        await foreach (var line in _runner.StreamAsync(
            repoPath, ["rev-parse", $"--disambiguate={prefix}"], '\n', ReadOptions, cancellationToken)
            .ConfigureAwait(false))
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                found = true;
            }
        }

        return found;
    }

    /// <summary>Lists the direct children of a tree. Git order: folders and files are mixed.</summary>
    public async Task<IReadOnlyList<TreeEntry>> ListAsync(
        string repoPath,
        string treeOid,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner
            .RunAsync(repoPath, ["ls-tree", "-z", "-l", "--end-of-options", treeOid], ReadOptions, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return LsTreeParser.Parse(result.StandardOutput);
    }

    /// <summary>
    /// Reads a file from the object database. A file larger than <paramref name="maxBytes"/> is not read:
    /// <paramref name="size"/> comes from <see cref="TreeEntry.Size"/>.
    /// </summary>
    public async Task<BlobContent> ReadBlobAsync(
        string repoPath,
        string oid,
        long size,
        int maxBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        if (size == 0)
        {
            return new BlobContent(BlobContentKind.Empty, string.Empty, 0);
        }

        if (size > maxBytes)
        {
            return new BlobContent(BlobContentKind.TooLarge, string.Empty, size);
        }

        using var buffer = new CappedStream((int)size, maxBytes);
        try
        {
            await _runner
                .RunToStreamAsync(repoPath, ["cat-file", "blob", oid], buffer, ReadOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (CappedStream.LimitExceededException)
        {
            return new BlobContent(BlobContentKind.TooLarge, string.Empty, buffer.Length);
        }

        var bytes = buffer.WrittenSpan;
        if (bytes.Length == 0)
        {
            return new BlobContent(BlobContentKind.Empty, string.Empty, 0);
        }

        if (BinarySniffer.HasNul(bytes))
        {
            return new BlobContent(BlobContentKind.Binary, string.Empty, bytes.Length);
        }

        var preamble = Encoding.UTF8.Preamble;
        var text = Utf8.GetString(bytes.StartsWith(preamble) ? bytes[preamble.Length..] : bytes);
        var kind = bytes.Length <= MaxLfsPointerBytes && IsLfsPointer(text)
            ? BlobContentKind.LfsPointer
            : BlobContentKind.Text;
        return new BlobContent(kind, text, bytes.Length);
    }

    /// <summary>
    /// Writes the exact bytes of a file to <paramref name="targetPath"/>. The data goes to a temporary file
    /// first, so a failure never leaves a partial file or removes an existing one.
    /// </summary>
    public async Task SaveBlobAsync(
        string repoPath,
        string oid,
        string targetPath,
        CancellationToken cancellationToken = default)
    {
        var directory = Path.GetDirectoryName(targetPath) ?? ".";
        var temporaryPath = Path.Combine(directory, $".wp-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var output = new FileStream(
                temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await _runner
                    .RunToStreamAsync(repoPath, ["cat-file", "blob", oid], output, ReadOptions, cancellationToken)
                    .ConfigureAwait(false);
            }

            File.Move(temporaryPath, targetPath, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The original exception is more useful than a failed cleanup.
            }

            throw;
        }
    }

    /// <summary>Streams the exact bytes of a blob into an open stream owned by the caller.</summary>
    public Task WriteBlobToStreamAsync(
        string repoPath,
        string oid,
        Stream destination,
        CancellationToken cancellationToken = default) =>
        _runner.RunToStreamAsync(repoPath, ["cat-file", "blob", oid], destination, ReadOptions, cancellationToken);

    private static bool IsLfsPointer(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.TrimEntries);
        return lines[0] == LfsPointerPrefix
            && lines.Any(line => line.StartsWith("oid sha256:", StringComparison.Ordinal))
            && lines.Any(line => line.StartsWith("size ", StringComparison.Ordinal));
    }

    private sealed class CappedStream : Stream
    {
        private readonly MemoryStream _inner;
        private readonly int _limit;

        public CappedStream(int capacity, int limit)
        {
            _inner = new MemoryStream(Math.Min(capacity, limit));
            _limit = limit;
        }

        public sealed class LimitExceededException : Exception;

        public ReadOnlySpan<byte> WrittenSpan => _inner.GetBuffer().AsSpan(0, (int)_inner.Length);

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => _inner.Length;

        public override long Position
        {
            get => _inner.Position;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            _inner.Write(buffer);
            if (_inner.Length > _limit)
            {
                throw new LimitExceededException();
            }
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Write(buffer.Span);
            return ValueTask.CompletedTask;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    /// <summary>Streams the paths of all files and submodules in a tree or other tree-ish.</summary>
    public async IAsyncEnumerable<string> ListAllPathsAsync(
        string repoPath,
        string treeish,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var path in _runner
            .StreamAsync(repoPath, ["ls-tree", "-r", "-z", "--name-only", "--end-of-options", treeish], '\0', ReadOptions, cancellationToken)
            .ConfigureAwait(false))
        {
            yield return path;
        }
    }
}
