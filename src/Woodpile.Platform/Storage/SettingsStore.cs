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
                var settings = Parse(json);
                if (settings is null)
                {
                    MoveCorruptFile();
                    return new Settings();
                }

                Normalize(settings);
                return settings;
            }
            catch (Exception exception) when (exception is JsonException or ArgumentException)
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

    private static Settings? Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, SettingsJsonContext.Default.Settings);
        }
        catch (JsonException)
        {
            return SettingsRepair.Read(json);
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
        settings.General.EditorCommand ??= Settings.GeneralSettings.DefaultEditorCommand;
        settings.General.TerminalCommand ??= string.Empty;
        settings.Window ??= new();
        settings.BrowserWindow ??= new();
        settings.CommitWindow ??= new();
        settings.DialogWindows ??= new();
        var emptyKinds = settings.DialogWindows
            .Where(entry => entry.Value is null)
            .Select(entry => entry.Key)
            .ToList();
        foreach (var kind in emptyKinds)
        {
            settings.DialogWindows.Remove(kind);
        }

        settings.Layout ??= new();
        settings.Layout.HistoryColumns ??= new();
        settings.Sidebar ??= new();
        settings.Sidebar.Sections ??= new();
        settings.Ui ??= new();
        settings.Ui.Theme ??= Settings.UiSettings.DefaultTheme;
        settings.Ui.Accent ??= Settings.UiSettings.DefaultAccent;
        settings.Ui.UiFontFamily ??= string.Empty;
        settings.Ui.UiFontWeight ??= Settings.UiSettings.DefaultFontWeight;
        settings.Ui.DiffFontFamily ??= Settings.UiSettings.DefaultDiffFontFamily;
        settings.Ui.DiffFontWeight ??= Settings.UiSettings.DefaultFontWeight;
        settings.Ui.DiffViewMode ??= Settings.UiSettings.DefaultDiffViewMode;
        settings.Ui.ImageDiffMode ??= Settings.UiSettings.DefaultImageDiffMode;
        settings.Ui.SyntaxMaxFileMegabytes =
            Settings.UiSettings.ClampSyntaxMaxFileMegabytes(settings.Ui.SyntaxMaxFileMegabytes);
        settings.Ui.SyntaxThemeLight ??= Settings.UiSettings.DefaultSyntaxThemeLight;
        settings.Ui.SyntaxThemeDark ??= Settings.UiSettings.DefaultSyntaxThemeDark;
        settings.Fetch ??= new();
        settings.Pull ??= new();
        settings.Push ??= new();
        settings.Commit ??= new();
        settings.Commit.GuideColumn = Settings.CommitSettings.NormalizeGuideColumn(settings.Commit.GuideColumn);
        settings.Worktree ??= new();
        settings.Snapshots ??= new();
        settings.Worktree.PathTemplate ??= Settings.WorktreeSettings.DefaultPathTemplate;
        settings.ExternalTools ??= new();
        settings.ExternalTools.DiffTool ??= string.Empty;
        settings.ExternalTools.DiffPath ??= string.Empty;
        settings.ExternalTools.DiffArguments ??= string.Empty;
        settings.ExternalTools.MergeTool ??= string.Empty;
        settings.ExternalTools.MergePath ??= string.Empty;
        settings.ExternalTools.MergeArguments ??= string.Empty;
        settings.Repositories ??= new();
        foreach (var key in settings.Repositories
                     .Where(repository => repository.Value is null)
                     .Select(repository => repository.Key)
                     .ToList())
        {
            settings.Repositories.Remove(key);
        }

        foreach (var repository in settings.Repositories.Values.OfType<Settings.RepositorySettings>())
        {
            repository.AllowedGuardFingerprints ??= [];
            repository.SidebarFolders ??= new();
            repository.SidebarFolders.Expanded ??= [];
            repository.SidebarFolders.Collapsed ??= [];
        }
    }
}
