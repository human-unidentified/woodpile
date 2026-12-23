using System.Diagnostics;

namespace Woodpile.Tests.Fixtures;

internal static class TestDirectory
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    // A killed git can leave a child ("sleep") or a watcher that holds the folder for a few seconds.
    // A folder that stays locked stays in the temp folder: it must not fail a test.
    public static void Delete(string path)
    {
        var watch = Stopwatch.StartNew();
        while (Directory.Exists(path))
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(path, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (watch.Elapsed > Timeout)
                {
                    return;
                }

                Thread.Sleep(50);
            }
        }
    }
}
