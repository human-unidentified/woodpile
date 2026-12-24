using System.Globalization;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>Reads the raw bytes of blobs by their object id, with no filters.</summary>
public sealed class BlobReader(GitRunner runner)
{
    // A partial clone downloads a missing object on read. A reader of optional data must not do that.
    // Old git versions ignore this variable and download the object.
    private static readonly GitOptions Options = new()
    {
        BackgroundRead = true,
        AdditionalEnvironment = new Dictionary<string, string> { ["GIT_NO_LAZY_FETCH"] = "1" },
    };

    /// <returns>
    /// One entry for each id. It has no content for a missing object, another kind of object or a blob over
    /// <paramref name="maxBytes"/>. Git gives the size first, so a large blob is never read.
    /// </returns>
    public async Task<IReadOnlyList<Blob>> ReadAsync(
        string repoPath,
        IReadOnlyList<string> ids,
        int maxBytes,
        CancellationToken cancellationToken = default)
    {
        var check = await runner
            .RunAsync(
                repoPath,
                ["cat-file", "--batch-check"],
                Options with { StandardInput = string.Concat(ids.Select(id => id + "\n")) },
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        // "<id> blob <size>" or "<id> missing", in the order of the input.
        var answers = check.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var blobs = new Blob[ids.Count];
        for (var i = 0; i < ids.Count && i < answers.Length; i++)
        {
            var parts = answers[i].TrimEnd('\r').Split(' ');
            if (parts is not [_, "blob", var length]
                || !long.TryParse(length, NumberStyles.None, CultureInfo.InvariantCulture, out var size))
            {
                continue;
            }

            if (size > maxBytes)
            {
                blobs[i] = new Blob(null, IsTooLarge: true);
                continue;
            }

            using var buffer = new MemoryStream((int)size);
            await runner
                .RunToStreamAsync(repoPath, ["cat-file", "blob", ids[i]], buffer, Options, cancellationToken)
                .ConfigureAwait(false);
            blobs[i] = new Blob(buffer.ToArray(), IsTooLarge: false);
        }

        return blobs;
    }
}
