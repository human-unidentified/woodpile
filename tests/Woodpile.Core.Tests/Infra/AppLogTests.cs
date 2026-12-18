using Woodpile.Core.Infra;

namespace Woodpile.Core.Tests.Infra;

public sealed class AppLogTests : IDisposable
{
    private readonly string _tempDirectory;

    public AppLogTests()
    {
        _tempDirectory = Directory.CreateTempSubdirectory("woodpile-log-").FullName;
    }

    [Fact]
    public void WriteCritical_AppendsExceptionDetails()
    {
        var log = new AppLog(Path.Combine(_tempDirectory, "logs"));

        log.WriteCritical("Test context", new InvalidOperationException("boom"));

        Assert.Equal(Path.Combine(_tempDirectory, "logs", "critical.log"), log.LogPath);
        var text = File.ReadAllText(log.LogPath);
        Assert.Contains("Test context", text);
        Assert.Contains("InvalidOperationException", text);
        Assert.Contains("boom", text);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }
}
