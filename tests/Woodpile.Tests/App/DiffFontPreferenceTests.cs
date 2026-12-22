using Woodpile.App.ViewModels;
using Woodpile.Platform.Storage;

namespace Woodpile.Tests.App;

public sealed class DiffFontPreferenceTests : IDisposable
{
    private const string MissingFamily = "Woodpile Missing Font 7f3a";
    private const string DefaultChain = "Cascadia Mono, Consolas";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "woodpile-font-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void MissingStoredFont_isKeptAsChoice_resolvesToFallback_andIsSavedUnchanged()
    {
        Directory.CreateDirectory(_folder);
        var store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        var settings = new Settings();
        settings.Ui.DiffFontFamily = "  " + MissingFamily + " ";
        store.Save(settings);

        var loaded = store.Load();
        var choice = DiffFontSettings.ReadFamily(loaded.Ui.DiffFontFamily, DefaultChain);
        var applied = FontFamilyFallback.Resolve(choice, DefaultChain, name => name == "Consolas");
        loaded.Ui.DiffFontFamily = choice;
        store.Save(loaded);

        Assert.Equal(MissingFamily, choice);
        Assert.Equal("Cascadia Mono, Consolas", applied);
        Assert.Equal(MissingFamily, store.Load().Ui.DiffFontFamily);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void BlankStoredFont_usesTheDefault(string? stored)
    {
        Assert.Equal(DefaultChain, DiffFontSettings.ReadFamily(stored, DefaultChain));
    }

    [Theory]
    [InlineData(7, 13)]
    [InlineData(33, 13)]
    [InlineData(8, 8)]
    [InlineData(32, 32)]
    public void StoredSize_outsideTheRangeUsesTheDefault(double stored, double expected)
    {
        Assert.Equal(expected, DiffFontSettings.ReadSize(stored, 13));
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }
}
