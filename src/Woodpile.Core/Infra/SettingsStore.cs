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
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new Settings();
            }

            if (root.TryGetProperty("layout", out var layout) && layout.ValueKind == JsonValueKind.String)
            {
                return ReadLegacy(root);
            }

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
    }

    private static Settings ReadLegacy(JsonElement root)
    {
        var settings = new Settings
        {
            OpenRepositories = ReadStringList(root, "openRepositories"),
            ActiveRepository = ReadString(root, "activeRepository"),
            RecentRepositories = ReadStringList(root, "recentRepositories"),
        };

        settings.Layout.Mode = ReadString(root, "layout") ?? settings.Layout.Mode;
        settings.Layout.HistoryHeight = ReadDouble(root, "historyHeight", settings.Layout.HistoryHeight);
        settings.Layout.FilesWidth = ReadDouble(root, "filesWidth", settings.Layout.FilesWidth);
        settings.Layout.RightDetailsWidth = ReadDouble(root, "rightDetailsWidth", settings.Layout.RightDetailsWidth);
        settings.Layout.RightFilesHeight = ReadDouble(root, "rightFilesHeight", settings.Layout.RightFilesHeight);
        settings.Layout.ChangesListWidth = ReadDouble(root, "changesListWidth", settings.Layout.ChangesListWidth);
        settings.Layout.HistoryColumns.Graph = ReadDouble(root, "historyGraphWidth", settings.Layout.HistoryColumns.Graph);
        settings.Layout.HistoryColumns.Author = ReadDouble(root, "historyAuthorWidth", settings.Layout.HistoryColumns.Author);
        settings.Layout.HistoryColumns.Date = ReadDouble(root, "historyDateWidth", settings.Layout.HistoryColumns.Date);
        settings.Layout.HistoryColumns.Commit = ReadDouble(root, "historyCommitWidth", settings.Layout.HistoryColumns.Commit);

        settings.Sidebar.Mode = ReadString(root, "sidebarMode") ?? settings.Sidebar.Mode;
        settings.Sidebar.Width = ReadDouble(root, "sidebarWidth", settings.Sidebar.Width);
        settings.Sidebar.ScrollOffset = ReadDouble(root, "sidebarScrollOffset", settings.Sidebar.ScrollOffset);
        settings.Sidebar.Sections.WorkingCopy = ReadBool(root, "sidebarWorkingCopyExpanded", settings.Sidebar.Sections.WorkingCopy);
        settings.Sidebar.Sections.Branches = ReadBool(root, "sidebarBranchesExpanded", settings.Sidebar.Sections.Branches);
        settings.Sidebar.Sections.Worktrees = ReadBool(root, "sidebarWorktreesExpanded", settings.Sidebar.Sections.Worktrees);
        settings.Sidebar.Sections.Remotes = ReadBool(root, "sidebarRemotesExpanded", settings.Sidebar.Sections.Remotes);
        settings.Sidebar.Sections.Tags = ReadBool(root, "sidebarTagsExpanded", settings.Sidebar.Sections.Tags);
        settings.Sidebar.Sections.Stash = ReadBool(root, "sidebarStashExpanded", settings.Sidebar.Sections.Stash);
        settings.Sidebar.Sections.Submodules = ReadBool(root, "sidebarSubmodulesExpanded", settings.Sidebar.Sections.Submodules);

        settings.Ui.Theme = ReadString(root, "theme") ?? settings.Ui.Theme;
        settings.Ui.ShowFullOutput = ReadBool(root, "showFullOutput", settings.Ui.ShowFullOutput);

        settings.Window.X = ReadNullableInt(root, "windowX");
        settings.Window.Y = ReadNullableInt(root, "windowY");
        settings.Window.Width = ReadNullableDouble(root, "windowWidth");
        settings.Window.Height = ReadNullableDouble(root, "windowHeight");
        settings.Window.Maximized = ReadBool(root, "windowMaximized", settings.Window.Maximized);

        settings.Fetch.FromAllRemotes = ReadBool(root, "fetchFromAllRemotes", settings.Fetch.FromAllRemotes);
        settings.Fetch.Prune = ReadBool(root, "fetchPrune", settings.Fetch.Prune);
        settings.Fetch.AllTags = ReadBool(root, "fetchAllTags", settings.Fetch.AllTags);
        settings.Fetch.OverwriteTags = ReadBool(root, "fetchOverwriteTags", settings.Fetch.OverwriteTags);

        settings.Pull.Remote = ReadString(root, "pullRemote") ?? settings.Pull.Remote;
        settings.Pull.CommitMerged = ReadBool(root, "pullCommitMerged", settings.Pull.CommitMerged);
        settings.Pull.IncludeMessages = ReadBool(root, "pullIncludeMessages", settings.Pull.IncludeMessages);
        settings.Pull.NoFastForward = ReadBool(root, "pullNoFastForward", settings.Pull.NoFastForward);
        settings.Pull.Rebase = ReadBool(root, "pullRebase", settings.Pull.Rebase);

        settings.Push.Remote = ReadString(root, "pushRemote") ?? settings.Push.Remote;
        settings.Push.Track = ReadBool(root, "pushTrack", settings.Push.Track);
        settings.Push.AllTags = ReadBool(root, "pushAllTags", settings.Push.AllTags);
        settings.Push.Force = ReadBool(root, "pushForce", settings.Push.Force);

        return settings;
    }

    private static List<string> ReadStringList(JsonElement root, string name)
    {
        var list = new List<string>();
        if (root.TryGetProperty(name, out var array) && array.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in array.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { } text)
                {
                    list.Add(text);
                }
            }
        }

        return list;
    }

    private static string? ReadString(JsonElement root, string name)
    {
        if (root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }

        return null;
    }

    private static bool ReadBool(JsonElement root, string name, bool fallback)
    {
        if (!root.TryGetProperty(name, out var value))
        {
            return fallback;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => fallback,
        };
    }

    private static double ReadDouble(JsonElement root, string name, double fallback)
    {
        if (root.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetDouble(out var result))
        {
            return result;
        }

        return fallback;
    }

    private static double? ReadNullableDouble(JsonElement root, string name)
    {
        if (root.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetDouble(out var result))
        {
            return result;
        }

        return null;
    }

    private static int? ReadNullableInt(JsonElement root, string name)
    {
        if (root.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out var result))
        {
            return result;
        }

        return null;
    }
}
