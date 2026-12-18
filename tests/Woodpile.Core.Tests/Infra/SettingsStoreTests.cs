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
    public void SaveAndLoad_RoundTripsWindowPlacementAndLayoutSizes()
    {
        var store = new SettingsStore(_settingsPath);
        var settings = new Settings
        {
            Window = new()
            {
                X = 40,
                Y = 60,
                Width = 1280.5,
                Height = 720,
                Maximized = true,
            },
            Layout = new()
            {
                Mode = "Right",
                HistoryHeight = 230,
                FilesWidth = 300,
                RightDetailsWidth = 390,
                RightFilesHeight = 160,
                ChangesListWidth = 410,
                HistoryColumns = new()
                {
                    Graph = 130,
                    Author = 190,
                    Date = 150,
                    Commit = 90,
                },
            },
            Sidebar = new()
            {
                Mode = "AutoHide",
                Width = 300,
                ScrollOffset = 140,
                Sections = new()
                {
                    WorkingCopy = false,
                    Branches = true,
                    Worktrees = false,
                    Remotes = true,
                    Tags = true,
                    Stash = true,
                    Submodules = true,
                },
            },
            Ui = new()
            {
                Theme = "Dark",
                ShowFullOutput = true,
            },
            Fetch = new()
            {
                FromAllRemotes = false,
                Prune = false,
                AllTags = false,
                OverwriteTags = true,
            },
            Pull = new()
            {
                Remote = "upstream",
                CommitMerged = false,
                IncludeMessages = true,
                NoFastForward = true,
                Rebase = true,
            },
            Push = new()
            {
                Remote = "fork",
                Track = false,
                AllTags = true,
                Force = true,
            },
        };

        store.Save(settings);
        var loaded = store.Load();

        Assert.Equal(40, loaded.Window.X);
        Assert.Equal(60, loaded.Window.Y);
        Assert.Equal(1280.5, loaded.Window.Width);
        Assert.Equal(720, loaded.Window.Height);
        Assert.True(loaded.Window.Maximized);
        Assert.Equal("Right", loaded.Layout.Mode);
        Assert.Equal(230, loaded.Layout.HistoryHeight);
        Assert.Equal(300, loaded.Layout.FilesWidth);
        Assert.Equal(390, loaded.Layout.RightDetailsWidth);
        Assert.Equal(160, loaded.Layout.RightFilesHeight);
        Assert.Equal(410, loaded.Layout.ChangesListWidth);
        Assert.Equal(130, loaded.Layout.HistoryColumns.Graph);
        Assert.Equal(190, loaded.Layout.HistoryColumns.Author);
        Assert.Equal(150, loaded.Layout.HistoryColumns.Date);
        Assert.Equal(90, loaded.Layout.HistoryColumns.Commit);
        Assert.Equal("AutoHide", loaded.Sidebar.Mode);
        Assert.Equal(300, loaded.Sidebar.Width);
        Assert.Equal(140, loaded.Sidebar.ScrollOffset);
        Assert.False(loaded.Sidebar.Sections.WorkingCopy);
        Assert.True(loaded.Sidebar.Sections.Branches);
        Assert.False(loaded.Sidebar.Sections.Worktrees);
        Assert.True(loaded.Sidebar.Sections.Remotes);
        Assert.True(loaded.Sidebar.Sections.Tags);
        Assert.True(loaded.Sidebar.Sections.Stash);
        Assert.True(loaded.Sidebar.Sections.Submodules);
        Assert.Equal("Dark", loaded.Ui.Theme);
        Assert.True(loaded.Ui.ShowFullOutput);
        Assert.False(loaded.Fetch.FromAllRemotes);
        Assert.False(loaded.Fetch.Prune);
        Assert.False(loaded.Fetch.AllTags);
        Assert.True(loaded.Fetch.OverwriteTags);
        Assert.Equal("upstream", loaded.Pull.Remote);
        Assert.False(loaded.Pull.CommitMerged);
        Assert.True(loaded.Pull.IncludeMessages);
        Assert.True(loaded.Pull.NoFastForward);
        Assert.True(loaded.Pull.Rebase);
        Assert.Equal("fork", loaded.Push.Remote);
        Assert.False(loaded.Push.Track);
        Assert.True(loaded.Push.AllTags);
        Assert.True(loaded.Push.Force);
        var json = File.ReadAllText(_settingsPath);
        Assert.Contains("\"window\"", json);
        Assert.Contains("\"layout\"", json);
        Assert.Contains("\"sidebar\"", json);
        Assert.Contains("\"fetch\"", json);
        Assert.Contains("\"pull\"", json);
        Assert.Contains("\"push\"", json);
    }

    [Fact]
    public void Load_LegacyFlatJson_MigratesToNestedSettings()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
        File.WriteAllText(_settingsPath, """
            {
              "openRepositories": ["C:\\repos\\one"],
              "activeRepository": "C:\\repos\\one",
              "recentRepositories": ["C:\\repos\\one"],
              "layout": "Right",
              "sidebarMode": "AutoHide",
              "theme": "Dark",
              "sidebarWidth": 300,
              "historyHeight": 240,
              "filesWidth": 280,
              "rightDetailsWidth": 400,
              "rightFilesHeight": 160,
              "changesListWidth": 420,
              "historyGraphWidth": 150,
              "historyAuthorWidth": 200,
              "historyDateWidth": 150,
              "historyCommitWidth": 90,
              "windowX": 40,
              "windowY": 60,
              "windowWidth": 1280.5,
              "windowHeight": 720,
              "windowMaximized": true,
              "sidebarWorkingCopyExpanded": false,
              "sidebarBranchesExpanded": true,
              "sidebarWorktreesExpanded": false,
              "sidebarRemotesExpanded": true,
              "sidebarTagsExpanded": true,
              "sidebarStashExpanded": true,
              "sidebarSubmodulesExpanded": true,
              "sidebarScrollOffset": 120,
              "fetchFromAllRemotes": false,
              "fetchPrune": false,
              "fetchAllTags": false,
              "fetchOverwriteTags": true,
              "pullRemote": "upstream",
              "pullCommitMerged": false,
              "pullIncludeMessages": true,
              "pullNoFastForward": true,
              "pullRebase": true,
              "pushRemote": "fork",
              "pushTrack": false,
              "pushAllTags": true,
              "pushForce": true,
              "showFullOutput": true
            }
            """);
        var store = new SettingsStore(_settingsPath);

        var loaded = store.Load();

        Assert.Equal([@"C:\repos\one"], loaded.OpenRepositories);
        Assert.Equal(@"C:\repos\one", loaded.ActiveRepository);
        Assert.Equal("Right", loaded.Layout.Mode);
        Assert.Equal(240, loaded.Layout.HistoryHeight);
        Assert.Equal(280, loaded.Layout.FilesWidth);
        Assert.Equal(400, loaded.Layout.RightDetailsWidth);
        Assert.Equal(160, loaded.Layout.RightFilesHeight);
        Assert.Equal(420, loaded.Layout.ChangesListWidth);
        Assert.Equal(150, loaded.Layout.HistoryColumns.Graph);
        Assert.Equal(200, loaded.Layout.HistoryColumns.Author);
        Assert.Equal(150, loaded.Layout.HistoryColumns.Date);
        Assert.Equal(90, loaded.Layout.HistoryColumns.Commit);
        Assert.Equal("AutoHide", loaded.Sidebar.Mode);
        Assert.Equal(300, loaded.Sidebar.Width);
        Assert.Equal(120, loaded.Sidebar.ScrollOffset);
        Assert.False(loaded.Sidebar.Sections.WorkingCopy);
        Assert.True(loaded.Sidebar.Sections.Branches);
        Assert.False(loaded.Sidebar.Sections.Worktrees);
        Assert.True(loaded.Sidebar.Sections.Remotes);
        Assert.True(loaded.Sidebar.Sections.Tags);
        Assert.True(loaded.Sidebar.Sections.Stash);
        Assert.True(loaded.Sidebar.Sections.Submodules);
        Assert.Equal("Dark", loaded.Ui.Theme);
        Assert.True(loaded.Ui.ShowFullOutput);
        Assert.Equal(40, loaded.Window.X);
        Assert.Equal(60, loaded.Window.Y);
        Assert.Equal(1280.5, loaded.Window.Width);
        Assert.Equal(720, loaded.Window.Height);
        Assert.True(loaded.Window.Maximized);
        Assert.False(loaded.Fetch.FromAllRemotes);
        Assert.False(loaded.Fetch.Prune);
        Assert.False(loaded.Fetch.AllTags);
        Assert.True(loaded.Fetch.OverwriteTags);
        Assert.Equal("upstream", loaded.Pull.Remote);
        Assert.False(loaded.Pull.CommitMerged);
        Assert.True(loaded.Pull.IncludeMessages);
        Assert.True(loaded.Pull.NoFastForward);
        Assert.True(loaded.Pull.Rebase);
        Assert.Equal("fork", loaded.Push.Remote);
        Assert.False(loaded.Push.Track);
        Assert.True(loaded.Push.AllTags);
        Assert.True(loaded.Push.Force);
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
