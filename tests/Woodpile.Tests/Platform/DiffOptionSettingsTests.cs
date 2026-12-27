using Woodpile.Platform.Storage;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Platform;

public sealed class DiffOptionSettingsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-settings-").FullName;

    public void Dispose() => TestDirectory.Delete(_folder);

    [Fact]
    public void FileWithoutTheDiffOptions_LoadsWithAllOffAndKeepsTheOldViewMode()
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, """{ "ui": { "diffViewMode": "SideBySide" } }""");

        var ui = new SettingsStore(path).Load().Ui;

        Assert.Equal("SideBySide", ui.DiffViewMode);
        Assert.False(ui.DiffIgnoreLineEndings);
        Assert.False(ui.DiffIgnoreWhitespace);
        Assert.False(ui.DiffCompactLineHeight);
        Assert.False(ui.BrowserHistoryFirstParent);
    }

    [Fact]
    public void DiffCompactLineHeight_TrueKey_LoadsAsTrue()
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, """{ "ui": { "diffCompactLineHeight": true } }""");

        var ui = new SettingsStore(path).Load().Ui;

        Assert.True(ui.DiffCompactLineHeight);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DiffCompactLineHeight_RoundTripsThroughSettingsFile(bool value)
    {
        var path = Path.Combine(_folder, "settings.json");
        var store = new SettingsStore(path);
        var settings = new Settings();
        settings.Ui.DiffCompactLineHeight = value;

        store.Save(settings);
        var reloaded = store.Load();

        Assert.Equal(value, reloaded.Ui.DiffCompactLineHeight);
        Assert.Contains($"\"diffCompactLineHeight\": {value.ToString().ToLowerInvariant()}", File.ReadAllText(path));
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
