using System.Text;
using System.Text.Json;
using Woodpile.Platform.Processes;

namespace Woodpile.Platform.Storage;

public sealed class SettingsStore
{
    private const int ReadAttempts = 3;
    private const int RetryDelayMilliseconds = 100;

    private readonly string _settingsPath;
    private bool _isReadOnly;

    public SettingsStore(string settingsPath)
    {
        if (string.IsNullOrWhiteSpace(settingsPath))
        {
            throw new ArgumentException("Settings path is required.", nameof(settingsPath));
        }

        _settingsPath = settingsPath;
    }

    public string SettingsPath => _settingsPath;

    public bool IsReadOnly => _isReadOnly;

    public Settings Load()
    {
        for (var attempt = 1; ; attempt++)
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
            catch (JsonException)
            {
                MoveCorruptFile();
                return new Settings();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (attempt >= ReadAttempts)
                {
                    _isReadOnly = true;
                    throw;
                }

                Thread.Sleep(RetryDelayMilliseconds);
            }
        }
    }

    public void Save(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (_isReadOnly)
        {
            return;
        }

        var directory = Path.GetDirectoryName(_settingsPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(settings, SettingsJsonContext.Default.Settings);
        var tempPath = $"{_settingsPath}.{Environment.ProcessId}.tmp";
        File.WriteAllText(tempPath, json, TextEncodings.Utf8NoBom);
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
        settings.BrowserWindow ??= new();
        settings.Layout ??= new();
        settings.Layout.HistoryColumns ??= new();
        settings.Sidebar ??= new();
        settings.Sidebar.Sections ??= new();
        settings.Ui ??= new();
        settings.Ui.Theme ??= "System";
        settings.Ui.Accent ??= "System";
        settings.Ui.UiFontFamily ??= string.Empty;
        settings.Ui.UiFontWeight ??= "Normal";
        settings.Ui.DiffFontFamily ??= "Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono";
        settings.Ui.DiffFontWeight ??= "Normal";
        settings.Ui.DiffViewMode ??= "Inline";
        settings.Fetch ??= new();
        settings.Pull ??= new();
        settings.Push ??= new();
        settings.Commit ??= new();
        settings.Commit.GuideColumn = Settings.CommitSettings.NormalizeGuideColumn(settings.Commit.GuideColumn);
        settings.Worktree ??= new();
        settings.Worktree.PathTemplate ??= ".worktrees/{branch}";
        settings.ExternalTools ??= new();
        settings.ExternalTools.DiffTool ??= string.Empty;
        settings.ExternalTools.DiffPath ??= string.Empty;
        settings.ExternalTools.DiffArguments ??= string.Empty;
        settings.ExternalTools.MergeTool ??= string.Empty;
        settings.ExternalTools.MergePath ??= string.Empty;
        settings.ExternalTools.MergeArguments ??= string.Empty;
        settings.Repositories ??= new();
        foreach (var repository in settings.Repositories.Values.OfType<Settings.RepositorySettings>())
        {
            repository.SidebarFolders ??= new();
            repository.SidebarFolders.Expanded ??= [];
            repository.SidebarFolders.Collapsed ??= [];
        }
    }
}
