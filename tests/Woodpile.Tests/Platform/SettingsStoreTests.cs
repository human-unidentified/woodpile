using Woodpile.Platform.Storage;

using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Platform;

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
    public void SaveAndLoad_KeepsTenDistinctRecentCommitMessagesPerRepository()
    {
        var store = new SettingsStore(_settingsPath);
        var settings = new Settings();
        var repository = new Settings.RepositorySettings();
        settings.Repositories["first"] = repository;
        settings.Repositories["second"] = new Settings.RepositorySettings();

        for (var index = 0; index < 11; index++)
        {
            repository.RememberCommitMessage($"Subject {index}\n\nBody");
        }

        repository.RememberCommitMessage("Subject 3\n\nBody");
        repository.RememberCommitMessage(" ");
        store.Save(settings);
        var loaded = store.Load();

        Assert.Equal(new[] { 3, 10, 9, 8, 7, 6, 5, 4, 2, 1 }.Select(index => $"Subject {index}\n\nBody"),
            loaded.Repositories["first"].RecentCommitMessages);
        Assert.Empty(loaded.Repositories["second"].RecentCommitMessages);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsListSettingsAndSidebarFolders()
    {
        var store = new SettingsStore(_settingsPath);
        var settings = new Settings { Ui = new() { BranchesAsTree = false, FilesAsTree = false, HighlightRows = false } };
        settings.Repositories["main"] = new Settings.RepositorySettings
        {
            SidebarFolders = new()
            {
                Expanded = ["tags/release", "remotes/origin/feature"],
                Collapsed = ["heads/задача"],
            },
        };

        store.Save(settings);
        var loaded = store.Load();

        Assert.False(loaded.Ui.BranchesAsTree);
        Assert.False(loaded.Ui.FilesAsTree);
        Assert.False(loaded.Ui.HighlightRows);
        var folders = loaded.Repositories["main"].SidebarFolders;
        Assert.Equal(["tags/release", "remotes/origin/feature"], folders.Expanded);
        Assert.Equal(["heads/задача"], folders.Collapsed);
    }

    [Fact]
    public void RowHighlight_IsOffByDefault_AndASavedChoiceStays()
    {
        Assert.False(new Settings().Ui.HighlightRows);
        var store = new SettingsStore(_settingsPath);
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
        File.WriteAllText(_settingsPath, """{ "ui": { "highlightRows": true } }""");

        Assert.True(store.Load().Ui.HighlightRows);
    }

    [Theory]
    [InlineData("""{ "autoFetchMinutes": 2.5 }""")]
    [InlineData("""{ "autoFetchMinutes": 99999999999 }""")]
    [InlineData("""{ "autoFetchMinutes": "5" }""")]
    [InlineData("""{ "autoFetchMinutes": null }""")]
    [InlineData("""{ "autoFetchMinutes": {} }""")]
    public void Load_WrongValueType_GivesTheDefaultOfThatSettingOnly(string general)
    {
        var store = new SettingsStore(_settingsPath);
        WriteSettings($$"""{ "openRepositories": ["/repos/first"], "general": {{general}} }""");

        var settings = store.Load();

        Assert.Equal(Settings.GeneralSettings.DefaultAutoFetchMinutes, settings.General.AutoFetchMinutes);
        Assert.Equal(["/repos/first"], settings.OpenRepositories);
        Assert.False(File.Exists(_settingsPath + ".bak"));
    }

    [Fact]
    public void Load_WrongValuesAtAnyDepth_KeepsTheRest()
    {
        var store = new SettingsStore(_settingsPath);
        WriteSettings(
            """
            {
              "openRepositories": ["/repos/first", 5, "/repos/second"],
              "recentRepositories": "none",
              "ui": { "highlightSyntax": "yes", "theme": 3, "accent": "Teal", "future": 1 },
              "fetch": { "prune": 0, "overwriteTags": true },
              "sidebar": true,
              "window": { "x": 1.5, "width": 800 },
              "repositories": {
                "C:\\repos\\a.b": { "historyGraphWidth": "wide", "baseBranch": "main" },
                "broken": 7
              }
            }
            """);

        var settings = store.Load();

        Assert.Equal(["/repos/first", "/repos/second"], settings.OpenRepositories);
        Assert.Empty(settings.RecentRepositories);
        Assert.True(settings.Ui.HighlightSyntax);
        Assert.Equal(Settings.UiSettings.DefaultTheme, settings.Ui.Theme);
        Assert.Equal("Teal", settings.Ui.Accent);
        Assert.True(settings.Ui.ExtensionData!.ContainsKey("future"));
        Assert.True(settings.Fetch.Prune);
        Assert.True(settings.Fetch.OverwriteTags);
        Assert.Equal(Settings.SidebarSettings.DefaultWidth, settings.Sidebar.Width);
        Assert.Null(settings.Window.X);
        Assert.Equal(800, settings.Window.Width);
        var (path, repository) = Assert.Single(settings.Repositories);
        Assert.Equal(@"C:\repos\a.b", path);
        Assert.Equal("main", repository.BaseBranch);
        Assert.Equal(0, repository.HistoryGraphWidth);
        Assert.False(File.Exists(_settingsPath + ".bak"));
    }

    [Theory]
    [InlineData("{ \"ui\": ")]
    [InlineData("[1]")]
    [InlineData("""{ "ui": 1, "ui": 2 }""")]
    public void Load_UnreadableFile_MovesItToBak(string text)
    {
        var store = new SettingsStore(_settingsPath);
        WriteSettings(text);

        Assert.Empty(store.Load().OpenRepositories);
        Assert.Equal(text, File.ReadAllText(_settingsPath + ".bak"));
    }

    private void WriteSettings(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
        File.WriteAllText(_settingsPath, text);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsSyntaxThemes()
    {
        var store = new SettingsStore(_settingsPath);

        store.Save(new Settings { Ui = new() { SyntaxThemeLight = "AtomOneLight", SyntaxThemeDark = "Dracula" } });
        var loaded = store.Load().Ui;

        Assert.Equal("AtomOneLight", loaded.SyntaxThemeLight);
        Assert.Equal("Dracula", loaded.SyntaxThemeDark);
    }

    [Fact]
    public void SyntaxColors_AreOnByDefault_AndASavedChoiceStays()
    {
        Assert.True(new Settings().Ui.HighlightSyntax);
        Assert.Equal(10, new Settings().Ui.SyntaxMaxFileMegabytes);
        var store = new SettingsStore(_settingsPath);

        store.Save(new Settings { Ui = new() { HighlightSyntax = false, SyntaxMaxFileMegabytes = 3 } });
        var loaded = store.Load().Ui;

        Assert.False(loaded.HighlightSyntax);
        Assert.Equal(3, loaded.SyntaxMaxFileMegabytes);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsExternalTools()
    {
        var store = new SettingsStore(_settingsPath);
        var settings = new Settings
        {
            ExternalTools = new()
            {
                DiffTool = "winmerge",
                DiffPath = @"C:\Tools\WinMergeU.exe",
                MergeTool = "custom",
                MergePath = "/usr/bin/my merge",
                MergeArguments = "$LOCAL $REMOTE $MERGED",
            },
        };

        store.Save(settings);
        var loaded = store.Load().ExternalTools;

        Assert.Equal("winmerge", loaded.DiffTool);
        Assert.Equal(@"C:\Tools\WinMergeU.exe", loaded.DiffPath);
        Assert.Equal("custom", loaded.MergeTool);
        Assert.Equal("/usr/bin/my merge", loaded.MergePath);
        Assert.Equal("$LOCAL $REMOTE $MERGED", loaded.MergeArguments);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsWindowPlacementAndLayoutSizes()
    {
        var store = new SettingsStore(_settingsPath);
        var settings = new Settings
        {
            General = new()
            {
                GitPath = @"C:\tools\git.exe",
                EditorCommand = "code",
                TerminalCommand = "wt",
                AutoFetchMinutes = 15,
            },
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
                OffFilesWidth = 330,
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
                Accent = "#123456",
                UiFontFamily = "Segoe UI",
                UiFontSize = 14,
                UiFontWeight = "Medium",
                DiffFontFamily = "Consolas",
                DiffFontSize = 16,
                DiffFontWeight = "Bold",
                DiffViewMode = "SideBySide",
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
            Worktree = new()
            {
                ActiveThresholdMinutes = 25,
                PathTemplate = ".wt/{branch}",
                InitSubmodules = false,
                OpenInVsCode = true,
            },
            Repositories = new()
            {
                [@"C:\repos\one"] = new Settings.RepositorySettings
                {
                    BaseBranch = "develop",
                    PullBehavior = "rebase",
                    IgnoreDirtySubmodules = true,
                    HealthSuggestionDismissed = true,
                    HistoryGraphWidth = 170,
                },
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
        Assert.Equal(330, loaded.Layout.OffFilesWidth);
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
        Assert.Equal(25, loaded.Worktree.ActiveThresholdMinutes);
        Assert.Equal(@"C:\tools\git.exe", loaded.General.GitPath);
        Assert.Equal("wt", loaded.General.TerminalCommand);
        Assert.Equal(15, loaded.General.AutoFetchMinutes);
        Assert.Equal("#123456", loaded.Ui.Accent);
        Assert.Equal("Segoe UI", loaded.Ui.UiFontFamily);
        Assert.Equal(14, loaded.Ui.UiFontSize);
        Assert.Equal("Medium", loaded.Ui.UiFontWeight);
        Assert.Equal("Consolas", loaded.Ui.DiffFontFamily);
        Assert.Equal(16, loaded.Ui.DiffFontSize);
        Assert.Equal("Bold", loaded.Ui.DiffFontWeight);
        Assert.Equal("SideBySide", loaded.Ui.DiffViewMode);
        Assert.Equal(".wt/{branch}", loaded.Worktree.PathTemplate);
        Assert.False(loaded.Worktree.InitSubmodules);
        Assert.True(loaded.Worktree.OpenInVsCode);
        var repository = loaded.Repositories[@"C:\repos\one"];
        Assert.Equal("develop", repository.BaseBranch);
        Assert.Equal("rebase", repository.PullBehavior);
        Assert.True(repository.IgnoreDirtySubmodules);
        Assert.True(repository.HealthSuggestionDismissed);
        Assert.Equal(170, repository.HistoryGraphWidth);
        var json = File.ReadAllText(_settingsPath);
        Assert.False(File.Exists(_settingsPath + ".tmp"));
        Assert.Contains("\"general\"", json);
        Assert.Contains("\"repositories\"", json);
        Assert.Contains("\"window\"", json);
        Assert.Contains("\"layout\"", json);
        Assert.Contains("\"sidebar\"", json);
        Assert.Contains("\"fetch\"", json);
        Assert.Contains("\"pull\"", json);
        Assert.Contains("\"push\"", json);
    }

    [Fact]
    public void Load_WhenFileLocked_BecomesReadOnlyAndSaveWritesNothing()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
        const string originalJson = """{"ui":{"theme":"Dark"}}""";
        File.WriteAllText(_settingsPath, originalJson);
        var store = new SettingsStore(_settingsPath);

        using (new FileStream(_settingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var exception = Record.Exception(() => store.Load());
            Assert.True(exception is IOException or UnauthorizedAccessException);
        }

        Assert.True(store.IsReadOnly);
        store.Save(new Settings());
        Assert.Equal(originalJson, File.ReadAllText(_settingsPath));
    }

    [Fact]
    public void Save_WhenMoveFails_UsesProcessSpecificTempFile()
    {
        Directory.CreateDirectory(_settingsPath);
        var store = new SettingsStore(_settingsPath);

        Assert.ThrowsAny<Exception>(() => store.Save(new Settings()));

        Assert.True(File.Exists($"{_settingsPath}.{Environment.ProcessId}.tmp"));
        Assert.False(File.Exists(_settingsPath + ".tmp"));
    }

    [Fact]
    public void Load_InvalidJson_BacksUpFileAndReturnsDefaults()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
        File.WriteAllText(_settingsPath, "{ not valid json");
        var store = new SettingsStore(_settingsPath);

        var settings = store.Load();

        Assert.Empty(settings.OpenRepositories);
        Assert.Null(settings.ActiveRepository);
        Assert.False(File.Exists(_settingsPath));
        Assert.True(File.Exists(_settingsPath + ".bak"));
    }

    [Fact]
    public void SaveAndLoad_PreservesUnknownFields()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
        File.WriteAllText(_settingsPath, """
            {
              "unknownTopLevel": 42,
              "ui": {
                "theme": "Dark",
                "unknownUiField": "keep-me"
              },
              "general": {
                "editorCommand": "code",
                "unknownGeneralField": true
              }
            }
            """);
        var store = new SettingsStore(_settingsPath);

        var loaded = store.Load();
        store.Save(loaded);
        var json = File.ReadAllText(_settingsPath);

        Assert.Equal("Dark", loaded.Ui.Theme);
        Assert.Contains("\"unknownTopLevel\": 42", json);
        Assert.Contains("\"unknownUiField\": \"keep-me\"", json);
        Assert.Contains("\"unknownGeneralField\": true", json);
    }

    [Fact]
    public void AppPaths_PortableFlag_PlacesSettingsInDataFolder()
    {
        var appDirectory = Path.Combine(Path.GetTempPath(), "woodpile-app");
        var paths = AppPaths.Create(
            appDirectory,
            _ => null,
            isWindows: true,
            isLinux: false,
            isMacOS: false,
            fileExists: path => path == Path.Combine(appDirectory, "portable.flag"));

        Assert.True(paths.IsPortable);
        Assert.Equal(Path.Combine(appDirectory, "data", "settings.json"), paths.SettingsPath);
        Assert.Equal(Path.Combine(appDirectory, "data", "logs"), paths.LogsDirectory);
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

    public void Dispose() => TestDirectory.Delete(_tempDirectory);
}
