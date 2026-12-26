namespace Woodpile.Git.Parsing;

internal static class StateFile
{
    // Git deletes these files. On Windows, a reader without FileShare.Delete makes the delete fail, and git can still exit with 0.
    public static async Task<string> ReadAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, useAsync: true);
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }
}
