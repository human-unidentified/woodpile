namespace Woodpile.Tests.Fixtures;

/// <summary>Deletes and moves files while a tab or a background read can still hold them open.</summary>
internal static class TestFileSystem
{
    private const int Attempts = 40;
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(25);

    public static void DeleteFile(string path) => Retry(() => File.Delete(path), Attempts, Delay);

    public static void DeleteDirectory(string path, bool recursive = false) =>
        Retry(() => Directory.Delete(path, recursive), Attempts, Delay);

    public static void MoveFile(string source, string destination) =>
        Retry(() => File.Move(source, destination), Attempts, Delay);

    public static void MoveDirectory(string source, string destination) =>
        Retry(() => Directory.Move(source, destination), Attempts, Delay);

    internal static void Retry(Action action, int attempts, TimeSpan delay)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (attempt >= attempts)
                {
                    throw;
                }
            }

            Thread.Sleep(delay);
        }
    }
}
