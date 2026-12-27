using Woodpile.Platform.Storage;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Platform;

public sealed class DiffOptionSettingsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-settings-").FullName;

    public void Dispose() => TestDirectory.Delete(_folder);

    [Fact]
    public void FileWithoutTheDiffOptions_LoadsWithBothOff()
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, """{ "ui": { "diffViewMode": "SideBySide" } }""");

        var ui = new SettingsStore(path).Load().Ui;

        Assert.False(ui.DiffIgnoreLineEndings);
        Assert.False(ui.DiffIgnoreWhitespace);
        Assert.False(ui.BrowserHistoryFirstParent);
    }

    [Fact]
    public void BrowserHistoryFirstParent_TrueKey_LoadsAsTrue()
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, """{ "ui": { "browserHistoryFirstParent": true } }""");

        var ui = new SettingsStore(path).Load().Ui;

        Assert.True(ui.BrowserHistoryFirstParent);
    }

    [Fact]
    public void BrowserHistoryFirstParent_WithNullUi_LoadsAsFalse()
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, """{ "ui": null }""");

        var ui = new SettingsStore(path).Load().Ui;

        Assert.False(ui.BrowserHistoryFirstParent);
    }
}
