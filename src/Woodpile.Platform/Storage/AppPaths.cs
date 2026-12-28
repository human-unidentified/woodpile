namespace Woodpile.Platform.Storage;

public sealed class AppPaths
{
    private AppPaths(bool isPortable, string settingsPath, string logsDirectory, string cacheDirectory)
    {
        IsPortable = isPortable;
        SettingsPath = settingsPath;
        LogsDirectory = logsDirectory;
        CacheDirectory = cacheDirectory;
    }

    public bool IsPortable { get; }

    public string SettingsPath { get; }

    public string LogsDirectory { get; }

    public string CacheDirectory { get; }

    public static AppPaths ForCurrentProcess() => Create(
        AppContext.BaseDirectory,
        Environment.GetEnvironmentVariable,
        OperatingSystem.IsWindows(),
        OperatingSystem.IsLinux(),
        OperatingSystem.IsMacOS(),
        File.Exists);

    /// <summary>Uses <paramref name="cacheDirectory"/> as the cache folder. Tests use it to keep files out of the profile.</summary>
    public static AppPaths ForCacheDirectory(string cacheDirectory) =>
        new(false, string.Empty, string.Empty, cacheDirectory);

    public static AppPaths Create(
        string baseDirectory,
        Func<string, string?> getEnvironmentVariable,
        bool isWindows,
        bool isLinux,
        bool isMacOS,
        Func<string, bool> fileExists)
    {
        if (fileExists(Path.Combine(baseDirectory, "portable.flag")))
        {
            var data = Path.Combine(baseDirectory, "data");
            return new AppPaths(
                isPortable: true,
                Path.Combine(data, "settings.json"),
                Path.Combine(data, "logs"),
                Path.Combine(data, "cache"));
        }

        if (isWindows)
        {
            var appData = getEnvironmentVariable("APPDATA")
                ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var localAppData = getEnvironmentVariable("LOCALAPPDATA")
                ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return new AppPaths(
                isPortable: false,
                Path.Combine(appData, "Woodpile", "settings.json"),
                Path.Combine(localAppData, "Woodpile", "logs"),
                Path.Combine(localAppData, "Woodpile", "cache"));
        }

        var home = getEnvironmentVariable("HOME")
            ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        if (isMacOS)
        {
            return new AppPaths(
                isPortable: false,
                Path.Combine(home, "Library", "Application Support", "Woodpile", "settings.json"),
                Path.Combine(home, "Library", "Logs", "Woodpile"),
                Path.Combine(home, "Library", "Caches", "Woodpile"));
        }

        var configRoot = getEnvironmentVariable("XDG_CONFIG_HOME") ?? Path.Combine(home, ".config");
        var stateRoot = getEnvironmentVariable("XDG_STATE_HOME") ?? Path.Combine(home, ".local", "state");
        var cacheRoot = getEnvironmentVariable("XDG_CACHE_HOME") ?? Path.Combine(home, ".cache");
        return new AppPaths(
            isPortable: false,
            Path.Combine(configRoot, "Woodpile", "settings.json"),
            Path.Combine(stateRoot, "Woodpile", "logs"),
            Path.Combine(cacheRoot, "Woodpile"));
    }
}
