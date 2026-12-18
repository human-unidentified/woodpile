using System.Text.Json;

namespace Woodpile.Core.Infra;

public sealed class SettingsStore
{
    private readonly string _settingsPath;

    public SettingsStore(string settingsPath)
    {
        if (string.IsNullOrWhiteSpace(settingsPath))
        {
            throw new ArgumentException("Settings path is required.", nameof(settingsPath));
        }

        _settingsPath = settingsPath;
    }

    public string SettingsPath => _settingsPath;

    public Settings Load()
    {
        try
        {
            if (!File.Exists(_settingsPath))
            {
                return new Settings();
            }

            var json = File.ReadAllText(_settingsPath);
            var settings = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.Settings) ?? new Settings();
            Normalize(settings);
            return settings;
        }
        catch (IOException)
        {
            return new Settings();
        }
        catch (UnauthorizedAccessException)
        {
            return new Settings();
        }
        catch (JsonException)
        {
            return new Settings();
        }
    }

    public void Save(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var directory = Path.GetDirectoryName(_settingsPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(settings, SettingsJsonContext.Default.Settings);
        File.WriteAllText(_settingsPath, json);
    }

    private static void Normalize(Settings settings)
    {
        settings.OpenRepositories ??= [];
        settings.RecentRepositories ??= [];
        settings.Window ??= new();
        settings.Layout ??= new();
        settings.Layout.HistoryColumns ??= new();
        settings.Sidebar ??= new();
        settings.Sidebar.Sections ??= new();
        settings.Ui ??= new();
        settings.Fetch ??= new();
        settings.Pull ??= new();
        settings.Push ??= new();
        settings.Worktree ??= new();
    }
}
