using Woodpile.Platform.Logging;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Trait("Category", "Integration")]
[Collection(HeadlessAppCollection.Name)]
public sealed class WindowDriverLogTests
{
    [Fact]
    public void ReadLogLines_ReadsTheLog_WhileTheAppWritesIt()
    {
        var folder = Directory.CreateTempSubdirectory("woodpile-window-log-").FullName;
        try
        {
            var log = new FileLog(folder);
            log.Info("app", "first");
            // The share mode of FileLog for a write.
            var share = OperatingSystem.IsWindows() ? FileShare.Read : FileShare.None;
            using var writer = new FileStream(log.CurrentLogPath, FileMode.Append, FileAccess.Write, share);

            Assert.Contains("first", Assert.Single(WindowDriver.ReadLogLines(log.CurrentLogPath)));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
