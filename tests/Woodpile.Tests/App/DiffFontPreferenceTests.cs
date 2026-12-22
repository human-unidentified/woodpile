using Woodpile.App.ViewModels;
using Woodpile.Platform.Storage;

namespace Woodpile.Tests.App;

public sealed class DiffFontPreferenceTests : IDisposable
{
    private const string MissingFamily = "Woodpile Missing Font 7f3a";
    private const string DefaultChain = "Cascadia Mono, Consolas";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "woodpile-font-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Resolve_usesTheFallbackChainButSettingsKeepTheUserChoice()
    {
        Directory.CreateDirectory(_folder);
        var store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        var settings = new Settings();
        settings.Ui.DiffFontFamily = MissingFamily;
        store.Save(settings);

        var stored = store.Load().Ui.DiffFontFamily;
        var applied = FontFamilyFallback.Resolve(stored, DefaultChain, name => name == "Consolas");
        store.Save(store.Load());

        Assert.Equal("Cascadia Mono, Consolas", applied);
        Assert.Equal(MissingFamily, store.Load().Ui.DiffFontFamily);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }
}
