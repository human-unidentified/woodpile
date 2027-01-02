using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>Reads the raw bytes of blobs by their object id, with no filters.</summary>
public sealed class BlobReader(GitRunner runner)
{
    private const int UsageErrorExitCode = 129;

    // A partial clone downloads a missing object on read. A reader of optional data must not do that.
    // Old git versions ignore this variable and download the object.
    private static readonly GitOptions Options = new()
    {
        BackgroundRead = true,
        AdditionalEnvironment = new Dictionary<string, string> { ["GIT_NO_LAZY_FETCH"] = "1" },
    };

    /// <summary>Git 2.36 added it. A test puts an option here that git does not have.</summary>
    internal string BatchCommandOption { get; init; } = "--batch-command";

    /// <param name="sizeKnown">Gets the size of each blob before its content is read.</param>
    /// <returns>
    /// One entry for each id. It has no content for a missing object, another kind of object or a blob over
    /// <paramref name="maxBytes"/>. Git gives the size first, so a large blob is never read.
    /// </returns>
    public async Task<IReadOnlyList<Blob>> ReadAsync(
        string repoPath,
        IReadOnlyList<string> ids,
        int maxBytes,
        Action<long>? sizeKnown = null,
        CancellationToken cancellationToken = default)
    {
        var blobs = new Blob[ids.Count];
        if (!runner.LacksBatchCommand)
        {
            try
            {
                await ReadInOneProcessAsync(repoPath, ids, maxBytes, sizeKnown, blobs, cancellationToken).ConfigureAwait(false);
                return blobs;
            }
            catch (GitException exception) when (exception.ExitCode == UsageErrorExitCode)
            {
                runner.LacksBatchCommand = true;
            }
        }

        await ReadInTwoProcessesAsync(repoPath, ids, maxBytes, sizeKnown, blobs, cancellationToken).ConfigureAwait(false);
        return blobs;
    }

    /// <returns>One entry for each id: the size of the blob, or null for a missing object or another kind.</returns>
    public async Task<IReadOnlyList<long?>> ReadSizesAsync(
        string repoPath,
        IReadOnlyList<string> ids,
        CancellationToken cancellationToken = default)
    {
        var sizes = new long?[ids.Count];
        await runner.RunDialogAsync(
            repoPath,
            ["cat-file", "--batch-check"],
            async (input, output, token) =>
            {
                var git = new BatchDialog(input, output);
                for (var i = 0; i < ids.Count; i++)
                {
                    var info = await git.AskAsync(ids[i], token).ConfigureAwait(false);
                    sizes[i] = info.IsBlob ? info.Size : null;
                }
            },
            Options,
            cancellationToken).ConfigureAwait(false);
        return sizes;
    }

    // The object can be gone since git gave its size. Then no content follows the answer.
    internal static async Task<Blob> ReadBlobAsync(BatchDialog git, string question, CancellationToken cancellationToken)
    {
        var answer = await git.AskAsync(question, cancellationToken).ConfigureAwait(false);
        return answer.IsBlob
            ? new Blob(await git.ReadContentAsync(answer.Size, cancellationToken).ConfigureAwait(false), IsTooLarge: false)
            : default;
    }

    // No process stays for the next request: on Windows it keeps the pack files open.
    private Task ReadInOneProcessAsync(
        string repoPath,
        IReadOnlyList<string> ids,
        int maxBytes,
        Action<long>? sizeKnown,
        Blob[] blobs,
        CancellationToken cancellationToken) =>
        runner.RunDialogAsync(
            repoPath,
            ["cat-file", BatchCommandOption],
            async (input, output, token) =>
            {
                var git = new BatchDialog(input, output);
                for (var i = 0; i < ids.Count; i++)
                {
                    var info = await git.AskAsync($"info {ids[i]}", token).ConfigureAwait(false);
                    if (!info.IsBlob)
                    {
                        continue;
                    }

                    sizeKnown?.Invoke(info.Size);
                    if (info.Size > maxBytes)
                    {
                        blobs[i] = new Blob(null, IsTooLarge: true);
                        continue;
                    }

                    blobs[i] = await ReadBlobAsync(git, $"contents {ids[i]}", token).ConfigureAwait(false);
                }
            },
            Options,
            cancellationToken);

    // For git before 2.36: one process gives the sizes, and one gives the contents that fit.
    private async Task ReadInTwoProcessesAsync(
        string repoPath,
        IReadOnlyList<string> ids,
        int maxBytes,
        Action<long>? sizeKnown,
        Blob[] blobs,
        CancellationToken cancellationToken)
    {
        var fitting = new List<int>(ids.Count);
        await runner.RunDialogAsync(
            repoPath,
            ["cat-file", "--batch-check"],
            async (input, output, token) =>
            {
                var git = new BatchDialog(input, output);
                for (var i = 0; i < ids.Count; i++)
                {
                    var info = await git.AskAsync(ids[i], token).ConfigureAwait(false);
                    if (!info.IsBlob)
                    {
                        continue;
                    }

                    sizeKnown?.Invoke(info.Size);
                    if (info.Size > maxBytes)
                    {
                        blobs[i] = new Blob(null, IsTooLarge: true);
                    }
                    else
                    {
                        fitting.Add(i);
                    }
                }
            },
            Options,
            cancellationToken).ConfigureAwait(false);
        if (fitting.Count == 0)
        {
            return;
        }

        await runner.RunDialogAsync(
            repoPath,
            ["cat-file", "--batch"],
            async (input, output, token) =>
            {
                var git = new BatchDialog(input, output);
                foreach (var i in fitting)
                {
                    blobs[i] = await ReadBlobAsync(git, ids[i], token).ConfigureAwait(false);
                }
            },
            Options,
            cancellationToken).ConfigureAwait(false);
    }
}
