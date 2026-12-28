using System.Security.Cryptography;

namespace Woodpile.App.ViewModels;

/// <summary>The object id, size, times and SHA-256 of a regular file, used to prove that a file did not change.</summary>
public sealed record FileContentIdentity(
    long Length,
    DateTime LastWriteTimeUtc,
    DateTime CreationTimeUtc,
    string Sha256,
    string? ObjectId = null)
{
    public static async Task<FileContentIdentity> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = FileSystemIdentity.OpenRegularFileRead(path)
            ?? throw new IOException("The file is not a regular file.");
        return await FromOpenStreamAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Hashes and identifies the file through the open handle, never by reopening its path.</summary>
    public static async Task<FileContentIdentity> FromOpenStreamAsync(
        FileStream stream,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!FileSystemIdentity.TryGetHandleInfo(stream.SafeFileHandle, out var before) || !before.IsRegular)
        {
            throw new IOException("The file is not a regular file.");
        }

        stream.Position = 0;
        var digest = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        var hash = Convert.ToHexString(digest);
        if (!FileSystemIdentity.TryGetHandleInfo(stream.SafeFileHandle, out var after)
            || !after.IsRegular
            || !string.Equals(before.ObjectId, after.ObjectId, StringComparison.Ordinal)
            || before.Length != after.Length
            || before.LastWriteUtc != after.LastWriteUtc
            || before.CreationUtc != after.CreationUtc)
        {
            throw new IOException("The file changed while it was read.");
        }

        return new FileContentIdentity(after.Length, after.LastWriteUtc, after.CreationUtc, hash, after.ObjectId);
    }

    public static bool Matches(FileContentIdentity left, FileContentIdentity right) =>
        left.Length == right.Length
        && left.LastWriteTimeUtc == right.LastWriteTimeUtc
        && left.CreationTimeUtc == right.CreationTimeUtc
        && string.Equals(left.Sha256, right.Sha256, StringComparison.OrdinalIgnoreCase)
        && (left.ObjectId is null || right.ObjectId is null
            || string.Equals(left.ObjectId, right.ObjectId, StringComparison.Ordinal));
}
