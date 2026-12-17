using Woodpile.Core.Infra;

namespace Woodpile.Core.Tests.Infra;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _tempDirectory;
    private readonly string _settingsPath;

    public SettingsStoreTests()
    {
        _tempDirectory = Directory.CreateTempSubdirectory("woodpile-settings-").FullName;
        _settingsPath = Path.Combine(_tempDirectory, "nested", "settings.json");
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        var store = new SettingsStore(_settingsPath);

        var settings = store.Load();

        Assert.Empty(settings.OpenRepositories);
        Assert.Null(settings.ActiveRepository);
        Assert.Empty(settings.RecentRepositories);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsTabsAndRecentRepositories()
    {
        var store = new SettingsStore(_settingsPath);
        var settings = new Settings
        {
            OpenRepositories = [@"C:\repos\первый", "/home/user/second"],
            ActiveRepository = "/home/user/second",
            RecentRepositories = [@"C:\repos\первый", "/home/user/second"],
        };

        store.Save(settings);
        var loaded = store.Load();

        Assert.Equal(settings.OpenRepositories, loaded.OpenRepositories);
        Assert.Equal(settings.ActiveRepository, loaded.ActiveRepository);
        Assert.Equal(settings.RecentRepositories, loaded.RecentRepositories);
        Assert.Contains("\"openRepositories\"", File.ReadAllText(_settingsPath));
    }

    [Fact]
    public void Load_InvalidJson_ReturnsDefaults()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
        File.WriteAllText(_settingsPath, "{ not valid json");
        var store = new SettingsStore(_settingsPath);

        var settings = store.Load();

        Assert.Empty(settings.OpenRepositories);
        Assert.Null(settings.ActiveRepository);
    }

    [Fact]
    public void AppPaths_PortableFlag_PlacesSettingsInDataFolder()
    {
        var paths = AppPaths.Create(
            @"C:\app",
            _ => null,
            isWindows: true,
            isLinux: false,
            isMacOS: false,
            fileExists: path => path == @"C:\app\portable.flag");

        Assert.True(paths.IsPortable);
        Assert.Equal(Path.Combine(@"C:\app", "data", "settings.json"), paths.SettingsPath);
        Assert.Equal(Path.Combine(@"C:\app", "data", "logs"), paths.LogsDirectory);
    }

    [Fact]
    public void AppPaths_Windows_UsesAppDataAndLocalAppData()
    {
        var env = new Dictionary<string, string?>
        {
            ["APPDATA"] = @"C:\Users\test\AppData\Roaming",
            ["LOCALAPPDATA"] = @"C:\Users\test\AppData\Local",
        };
        var paths = AppPaths.Create(
            @"C:\app",
            name => env.GetValueOrDefault(name),
            isWindows: true,
            isLinux: false,
            isMacOS: false,
            fileExists: _ => false);

        Assert.False(paths.IsPortable);
        Assert.Equal(Path.Combine(@"C:\Users\test\AppData\Roaming", "Woodpile", "settings.json"), paths.SettingsPath);
        Assert.Equal(Path.Combine(@"C:\Users\test\AppData\Local", "Woodpile", "logs"), paths.LogsDirectory);
        Assert.Equal(Path.Combine(@"C:\Users\test\AppData\Local", "Woodpile", "cache"), paths.CacheDirectory);
    }

    [Fact]
    public void AppPaths_Linux_UsesXdgDirectories()
    {
        var env = new Dictionary<string, string?>
        {
            ["HOME"] = "/home/test",
            ["XDG_CONFIG_HOME"] = "/home/test/.config-custom",
        };
        var paths = AppPaths.Create(
            "/opt/app",
            name => env.GetValueOrDefault(name),
            isWindows: false,
            isLinux: true,
            isMacOS: false,
            fileExists: _ => false);

        Assert.Equal(Path.Combine("/home/test/.config-custom", "Woodpile", "settings.json"), paths.SettingsPath);
        Assert.Equal(Path.Combine("/home/test", ".local", "state", "Woodpile", "logs"), paths.LogsDirectory);
        Assert.Equal(Path.Combine("/home/test", ".cache", "Woodpile"), paths.CacheDirectory);
    }

    [Fact]
    public void AppPaths_MacOS_UsesLibraryDirectories()
    {
        var env = new Dictionary<string, string?> { ["HOME"] = "/Users/test" };
        var paths = AppPaths.Create(
            "/Applications/Woodpile.app",
            name => env.GetValueOrDefault(name),
            isWindows: false,
            isLinux: false,
            isMacOS: true,
            fileExists: _ => false);

        Assert.Equal(Path.Combine("/Users/test", "Library", "Application Support", "Woodpile", "settings.json"), paths.SettingsPath);
        Assert.Equal(Path.Combine("/Users/test", "Library", "Logs", "Woodpile"), paths.LogsDirectory);
        Assert.Equal(Path.Combine("/Users/test", "Library", "Caches", "Woodpile"), paths.CacheDirectory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }
}
