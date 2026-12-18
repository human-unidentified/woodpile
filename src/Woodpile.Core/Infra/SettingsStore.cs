using System.Text;
using System.Text.Json;

namespace Woodpile.Core.Infra;

public sealed class SettingsStore
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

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
            var settings = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.Settings);
            if (settings is null)
            {
                MoveCorruptFile();
                return new Settings();
            }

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
            MoveCorruptFile();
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
        var tempPath = _settingsPath + ".tmp";
        File.WriteAllText(tempPath, json, Utf8NoBom);
        File.Move(tempPath, _settingsPath, overwrite: true);
    }

    private void MoveCorruptFile()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                File.Move(_settingsPath, _settingsPath + ".bak", overwrite: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void Normalize(Settings settings)
    {
        settings.OpenRepositories ??= [];
        settings.RecentRepositories ??= [];
        settings.General ??= new();
        settings.General.GitPath ??= string.Empty;
        settings.General.EditorCommand ??= "code";
        settings.General.TerminalCommand ??= string.Empty;
        settings.Window ??= new();
        settings.Layout ??= new();
        settings.Layout.HistoryColumns ??= new();
        settings.Sidebar ??= new();
        settings.Sidebar.Sections ??= new();
        settings.Ui ??= new();
        settings.Ui.Theme ??= "System";
        settings.Ui.Accent ??= "System";
        settings.Ui.UiFontFamily ??= string.Empty;
        settings.Ui.UiFontStyle ??= "Normal";
        settings.Ui.UiFontWeight ??= "Normal";
        settings.Ui.UiFontStretch ??= "Normal";
        settings.Ui.DiffFontFamily ??= "Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono";
        settings.Ui.DiffFontStyle ??= "Normal";
        settings.Ui.DiffFontWeight ??= "Normal";
        settings.Ui.DiffFontStretch ??= "Normal";
        settings.Fetch ??= new();
        settings.Pull ??= new();
        settings.Push ??= new();
        settings.Worktree ??= new();
        settings.Worktree.PathTemplate ??= ".worktrees/{branch}";
        settings.Repositories ??= new();
    }
}
