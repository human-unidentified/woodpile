using Woodpile.App.ViewModels;
using Woodpile.Platform.Logging;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

public sealed class UiErrorsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-errors-").FullName;

    public void Dispose() => TestDirectory.Delete(_folder);

    [Fact]
    public void Failed_WritesTheErrorToTheLog_AndGivesTheShortText()
    {
        var log = new FileLog(_folder);

        var message = UiErrors.Failed(log, "Could not do it.", new InvalidOperationException("the cause"));

        Assert.Equal("Could not do it. Details are in the log file.", message);
        var written = File.ReadAllText(log.CurrentLogPath);
        Assert.Contains("Could not do it.: System.InvalidOperationException: the cause", written);
    }
}
