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
        var result = await _runner
            .RunAsync(
                repoPath,
                ["rev-parse", "--verify", "--end-of-options", $"{reference}^{{commit}}"],
                ReadOptions,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return result.StandardOutput.Trim();
    }

    /// <summary>Lists the direct children of a tree. Git order: folders and files are mixed.</summary>
    public async Task<IReadOnlyList<TreeEntry>> ListAsync(
        string repoPath,
        string treeOid,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner
            .RunAsync(repoPath, ["ls-tree", "-z", "-l", treeOid], ReadOptions, cancellationToken: cancellationToken)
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
        if (size == 0)
        {
            return new BlobContent(BlobContentKind.Empty, string.Empty, 0);
        }

        if (size > maxBytes)
        {
            return new BlobContent(BlobContentKind.TooLarge, string.Empty, size);
        }

        using var buffer = new MemoryStream((int)size);
        await _runner
            .RunToStreamAsync(repoPath, ["cat-file", "blob", oid], buffer, ReadOptions, cancellationToken)
            .ConfigureAwait(false);

        var bytes = buffer.GetBuffer().AsSpan(0, (int)buffer.Length);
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
        var kind = bytes.Length <= MaxLfsPointerBytes && text.StartsWith(LfsPointerPrefix, StringComparison.Ordinal)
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
        var temporaryPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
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
            File.Delete(temporaryPath);
            throw;
        }
    }

    /// <summary>Streams the paths of all files and submodules in a commit.</summary>
    public async IAsyncEnumerable<string> ListAllPathsAsync(
        string repoPath,
        string commitSha,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var path in _runner
            .StreamAsync(repoPath, ["ls-tree", "-r", "-z", "--name-only", commitSha], '\0', ReadOptions, cancellationToken)
            .ConfigureAwait(false))
        {
            yield return path;
        }
    }
}
