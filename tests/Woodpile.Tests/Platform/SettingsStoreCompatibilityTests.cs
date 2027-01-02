using Woodpile.Platform.Storage;

using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Platform;

public sealed class SettingsStoreCompatibilityTests : IDisposable
{
    private readonly string _tempDirectory = Directory.CreateTempSubdirectory("woodpile-settings-compat-").FullName;

    public void Dispose() => TestDirectory.Delete(_tempDirectory);

    // The files in TestData are settings.json files written by the released versions.
    [Theory]
    [InlineData("v0.1.1", "code", false)]
    [InlineData("v0.1.2", "cursor", true)]
    [InlineData("v0.1.3", "cursor", true)]
    public void Load_SettingsFileOfReleasedVersion_KeepsValuesAndFillsNewFieldsWithDefaults(
        string version,
        string expectedEditor,
        bool hasRepositories)
    {
        var settings = CreateStore(CopyGolden(version)).Load();

        Assert.Equal([@"C:\repos\первый", "/home/user/second"], settings.OpenRepositories);
        Assert.Equal("/home/user/second", settings.ActiveRepository);
        Assert.Equal(3, settings.RecentRepositories.Count);
        Assert.Equal(40, settings.Window.X);
        Assert.Equal(1280.5, settings.Window.Width);
        Assert.True(settings.Window.Maximized);
        Assert.Equal("Right", settings.Layout.Mode);
        Assert.Equal(230, settings.Layout.HistoryHeight);
        Assert.Equal(0, settings.Layout.CommitHeaderHeight);
        Assert.Equal(300, settings.Sidebar.Width);
        Assert.True(settings.Sidebar.Sections.Remotes);
        Assert.Equal("Dark", settings.Ui.Theme);
        Assert.False(settings.Fetch.Prune);
        Assert.Equal("upstream", settings.Pull.Remote);
        Assert.True(settings.Pull.Rebase);
        Assert.True(settings.Push.Force);
        Assert.Equal(25, settings.Worktree.ActiveThresholdMinutes);
        Assert.Equal(expectedEditor, settings.General.EditorCommand);

        Assert.Equal("Inline", settings.Ui.DiffViewMode);
        Assert.False(settings.Ui.DiffCompactLineHeight);
        Assert.Equal("System", settings.Ui.Accent);
        Assert.Equal(".worktrees/{branch}", settings.Worktree.PathTemplate);
        Assert.Equal(string.Empty, settings.General.GitPath);
        Assert.True(settings.Commit.ShowColumnGuide);
        Assert.Equal(72, settings.Commit.GuideColumn);
        Assert.False(settings.Commit.PushAfterCommit);
        Assert.Null(settings.BrowserWindow.X);
        Assert.Null(settings.BrowserWindow.Width);
        Assert.False(settings.BrowserWindow.Maximized);
        Assert.Equal(0, settings.Ui.BrowserTreeWidth);
        Assert.False(settings.Ui.BrowserHistoryFirstParent);
        if (hasRepositories)
        {
            Assert.Equal("develop", settings.Repositories["/home/user/second"].BaseBranch);
        }
        else
        {
            Assert.Empty(settings.Repositories);
        }
    }

    [Theory]
    [InlineData("v0.1.1")]
    [InlineData("v0.1.2")]
    [InlineData("v0.1.3")]
    public void SaveAfterLoad_SettingsFileOfReleasedVersion_KeepsValues(string version)
    {
        var path = CopyGolden(version);
        var store = CreateStore(path);

        store.Save(store.Load());
        var reloaded = CreateStore(path).Load();

        Assert.Equal("Dark", reloaded.Ui.Theme);
        Assert.Equal([@"C:\repos\первый", "/home/user/second"], reloaded.OpenRepositories);
        Assert.Equal(25, reloaded.Worktree.ActiveThresholdMinutes);
        Assert.Contains("\"general\"", File.ReadAllText(path));
    }

    [Fact]
    public void SaveAfterLoad_BrowserWindowSettings_AreKept()
    {
        var path = CopyGolden("v0.1.3");
        var store = CreateStore(path);
        var settings = store.Load();
        settings.BrowserWindow.X = 120;
        settings.BrowserWindow.Width = 900.5;
        settings.BrowserWindow.Maximized = true;
        settings.Ui.BrowserTreeWidth = 310;
        settings.Ui.BrowserHistoryFirstParent = true;

        store.Save(settings);
        var reloaded = CreateStore(path).Load();

        Assert.Equal(120, reloaded.BrowserWindow.X);
        Assert.Equal(900.5, reloaded.BrowserWindow.Width);
        Assert.True(reloaded.BrowserWindow.Maximized);
        Assert.Equal(310, reloaded.Ui.BrowserTreeWidth);
        Assert.True(reloaded.Ui.BrowserHistoryFirstParent);
        Assert.Equal(40, reloaded.Window.X);
    }

    [Fact]
    public void CommitWindow_OldSettingsFile_UsesDefaults()
    {
        var settings = CreateStore(CopyGolden("v0.1.3")).Load();

        Assert.Null(settings.CommitWindow.X);
        Assert.Null(settings.CommitWindow.Width);
        Assert.False(settings.CommitWindow.Maximized);
        Assert.Equal(0, settings.Ui.CommitWindowFilesWidth);
        Assert.Equal(0, settings.Ui.CommitWindowHeaderHeight);
    }

    [Fact]
    public void SaveAfterLoad_CommitWindowSettings_AreKept()
    {
        var path = CopyGolden("v0.1.3");
        var store = CreateStore(path);
        var settings = store.Load();
        settings.CommitWindow.X = 140;
        settings.CommitWindow.Width = 950.5;
        settings.CommitWindow.Maximized = true;
        settings.Ui.CommitWindowFilesWidth = 260;
        settings.Ui.CommitWindowHeaderHeight = 180;

        store.Save(settings);
        var reloaded = CreateStore(path).Load();

        Assert.Equal(140, reloaded.CommitWindow.X);
        Assert.Equal(950.5, reloaded.CommitWindow.Width);
        Assert.True(reloaded.CommitWindow.Maximized);
        Assert.Equal(260, reloaded.Ui.CommitWindowFilesWidth);
        Assert.Equal(180, reloaded.Ui.CommitWindowHeaderHeight);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BrowserHistoryFirstParent_RoundTrips(bool value)
    {
        var path = Path.Combine(_tempDirectory, "settings.json");
        var store = CreateStore(path);
        var settings = store.Load();
        settings.Ui.BrowserHistoryFirstParent = value;

        store.Save(settings);
        var reloaded = CreateStore(path).Load();

        Assert.Equal(value, reloaded.Ui.BrowserHistoryFirstParent);
    }

    [Fact]
    public void ConfirmClose_OldSettingsFile_IsOn()
    {
        var settings = CreateStore(CopyGolden("v0.1.3")).Load();

        Assert.True(settings.General.ConfirmClose);
    }

    [Fact]
    public void ConfirmCloseTab_OldSettingsFile_IsOn()
    {
        var settings = CreateStore(CopyGolden("v0.1.3")).Load();

        Assert.True(settings.General.ConfirmCloseTab);
    }

    [Fact]
    public void ConfirmCloseQuestions_RoundTripThroughJson()
    {
        var path = Path.Combine(_tempDirectory, "settings.json");
        var store = CreateStore(path);
        var settings = store.Load();
        settings.General.ConfirmClose = false;
        settings.General.ConfirmCloseTab = false;

        store.Save(settings);
        var reloaded = CreateStore(path).Load();

        Assert.False(reloaded.General.ConfirmClose);
        Assert.False(reloaded.General.ConfirmCloseTab);
    }

    [Fact]
    public void DiffCompactLineHeight_OldSettingsFile_LoadsOffAndAcceptsTheNewKeyOnSave()
    {
        var path = CopyGolden("v0.1.3");
        var store = CreateStore(path);
        var settings = store.Load();
        Assert.False(settings.Ui.DiffCompactLineHeight);

        settings.Ui.DiffCompactLineHeight = true;
        store.Save(settings);
        var reloaded = CreateStore(path).Load();

        Assert.True(reloaded.Ui.DiffCompactLineHeight);
        Assert.Equal("Inline", reloaded.Ui.DiffViewMode);
    }

    [Fact]
    public void BrowserHistoryFirstParent_UnknownFieldBesideIt_IsKeptOnSave()
    {
        var path = WriteSettings(
            """{ "ui": { "browserHistoryFirstParent": true, "futureField": 1 } }""");
        var store = CreateStore(path);
        var settings = store.Load();
        Assert.True(settings.Ui.BrowserHistoryFirstParent);

        store.Save(settings);

        var json = File.ReadAllText(path);
        Assert.Contains("\"browserHistoryFirstParent\": true", json);
        Assert.Contains("\"futureField\": 1", json);
    }

    [Fact]
    public void Load_SettingsFileWithoutListKeys_UsesTheirDefaults()
    {
        var settings = CreateStore(CopyGolden("v0.1.3")).Load();

        Assert.True(settings.Ui.BranchesAsTree);
        Assert.True(settings.Ui.FilesAsTree);
        Assert.False(settings.Ui.HighlightRows);
        var folders = settings.Repositories["/home/user/second"].SidebarFolders;
        Assert.Empty(folders.Expanded);
        Assert.Empty(folders.Collapsed);
    }

    [Fact]
    public void UiSettings_UnknownField_IsKeptOnSave()
    {
        var path = WriteSettings("""{ "ui": { "theme": "Dark", "futureField": 1 } }""");
        var store = CreateStore(path);

        store.Save(store.Load());

        Assert.Contains("\"futureField\": 1", File.ReadAllText(path));
    }

    [Fact]
    public void SidebarFolders_UnknownField_IsKeptOnSave()
    {
        var path = WriteSettings("""{ "repositories": { "main": { "sidebarFolders": { "futureField": 1 } } } }""");
        var store = CreateStore(path);

        store.Save(store.Load());

        Assert.Contains("\"futureField\": 1", File.ReadAllText(path));
    }

    [Theory]
    [InlineData("""{ "repositories": { "main": { "sidebarFolders": null } } }""")]
    [InlineData("""{ "repositories": { "main": { "sidebarFolders": { "expanded": null, "collapsed": null } } } }""")]
    public void Load_SidebarFoldersSetToNull_UsesEmptyLists(string json)
    {
        var folders = CreateStore(WriteSettings(json)).Load().Repositories["main"].SidebarFolders;

        Assert.Empty(folders.Expanded);
        Assert.Empty(folders.Collapsed);
    }

    [Fact]
    public void Load_RepositoryEntrySetToNull_IsRemoved()
    {
        var path = WriteSettings("""{ "repositories": { "broken": null, "main": { "baseBranch": "develop" } } }""");

        var settings = CreateStore(path).Load();

        var repository = Assert.Single(settings.Repositories);
        Assert.Equal("main", repository.Key);
        Assert.Equal("develop", repository.Value.BaseBranch);
    }

    [Fact]
    public void CommitDrafts_RoundTripThroughJson()
    {
        var path = Path.Combine(_tempDirectory, "settings.json");
        var key = @"C:\Работа\my repo";
        var store = CreateStore(path);
        var settings = store.Load();
        settings.Repositories["main"] = new Settings.RepositorySettings
        {
            CommitDrafts = { [key] = "Тема\r\n\r\nline two" },
        };

        store.Save(settings);
        var reloaded = CreateStore(path).Load();

        Assert.Equal("Тема\r\n\r\nline two", reloaded.Repositories["main"].CommitDrafts[key]);
    }

    [Fact]
    public void RepositorySettings_WithoutCommitDrafts_LoadsEmptyDictionary()
    {
        var path = WriteSettings("""{ "repositories": { "main": { "baseBranch": "develop" } } }""");

        var repository = CreateStore(path).Load().Repositories["main"];

        Assert.NotNull(repository.CommitDrafts);
        Assert.Empty(repository.CommitDrafts);
        Assert.Empty(repository.AmendDrafts);
    }

    [Fact]
    public void RepositorySettings_UnknownField_IsKeptOnSave()
    {
        var path = WriteSettings("""{ "repositories": { "main": { "baseBranch": "develop", "futureField": 1 } } }""");
        var store = CreateStore(path);

        store.Save(store.Load());

        Assert.Contains("\"futureField\": 1", File.ReadAllText(path));
    }

    [Fact]
    public void Load_SectionsSetToNull_UsesDefaults()
    {
        var path = WriteSettings("""
            {
              "openRepositories": null,
              "recentRepositories": null,
              "general": null,
              "window": null,
              "browserWindow": null,
              "layout": null,
              "sidebar": null,
              "ui": null,
              "fetch": null,
              "pull": null,
              "push": null,
              "worktree": null,
              "repositories": null
            }
            """);

        var settings = CreateStore(path).Load();

        Assert.Empty(settings.OpenRepositories);
        Assert.Empty(settings.RecentRepositories);
        Assert.Equal("code", settings.General.EditorCommand);
        Assert.Null(settings.BrowserWindow.Height);
        Assert.Equal("System", settings.Ui.Theme);
        Assert.Equal("Inline", settings.Ui.DiffViewMode);
        Assert.False(settings.Ui.DiffCompactLineHeight);
        Assert.Equal("Bottom", settings.Layout.Mode);
        Assert.Equal(120, settings.Layout.HistoryColumns.Graph);
        Assert.True(settings.Sidebar.Sections.WorkingCopy);
        Assert.Equal("origin", settings.Pull.Remote);
        Assert.Equal(".worktrees/{branch}", settings.Worktree.PathTemplate);
        Assert.False(settings.Ui.BrowserHistoryFirstParent);
        Assert.Empty(settings.Repositories);
    }

    [Fact]
    public void Load_NestedSectionsAndStringsSetToNull_UsesDefaults()
    {
        var path = WriteSettings("""
            {
              "general": { "gitPath": null, "editorCommand": null, "terminalCommand": null },
              "layout": { "historyColumns": null },
              "sidebar": { "sections": null },
              "ui": { "theme": null, "accent": null, "uiFontFamily": null, "diffFontFamily": null, "diffViewMode": null },
              "worktree": { "pathTemplate": null }
            }
            """);

        var settings = CreateStore(path).Load();

        Assert.Equal(string.Empty, settings.General.GitPath);
        Assert.Equal("code", settings.General.EditorCommand);
        Assert.Equal(string.Empty, settings.General.TerminalCommand);
        Assert.Equal(120, settings.Layout.HistoryColumns.Graph);
        Assert.True(settings.Sidebar.Sections.Branches);
        Assert.Equal("System", settings.Ui.Theme);
        Assert.Equal("System", settings.Ui.Accent);
        Assert.Equal(string.Empty, settings.Ui.UiFontFamily);
        Assert.Equal("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono", settings.Ui.DiffFontFamily);
        Assert.Equal("Inline", settings.Ui.DiffViewMode);
        Assert.Equal(".worktrees/{branch}", settings.Worktree.PathTemplate);
    }

    [Theory]
    [InlineData(19, 72)]
    [InlineData(20, 20)]
    [InlineData(100, 100)]
    [InlineData(200, 200)]
    [InlineData(201, 72)]
    [InlineData(0, 72)]
    [InlineData(-5, 72)]
    public void Load_CommitGuideColumn_FallsBackToDefaultOutsideRange(int stored, int expected)
    {
        var path = WriteSettings($$"""{ "commit": { "showColumnGuide": false, "guideColumn": {{stored}} } }""");

        var settings = CreateStore(path).Load();

        Assert.False(settings.Commit.ShowColumnGuide);
        Assert.Equal(expected, settings.Commit.GuideColumn);
    }

    [Fact]
    public void Load_CommitSectionSetToNull_UsesDefaults()
    {
        var settings = CreateStore(WriteSettings("""{ "commit": null }""")).Load();

        Assert.True(settings.Commit.ShowColumnGuide);
        Assert.Equal(72, settings.Commit.GuideColumn);
    }

    [Fact]
    public void Load_FileWithNullLiteral_BacksUpFileAndReturnsDefaults()
    {
        var path = WriteSettings("null");

        var settings = CreateStore(path).Load();

        Assert.Empty(settings.OpenRepositories);
        Assert.Equal("code", settings.General.EditorCommand);
        Assert.False(File.Exists(path));
        Assert.True(File.Exists(path + ".bak"));
    }

    private string CopyGolden(string version)
    {
        var source = Path.Combine(AppContext.BaseDirectory, "Platform", "TestData", $"settings-{version}.json");
        var target = Path.Combine(_tempDirectory, $"settings-{version}.json");
        File.Copy(source, target);
        return target;
    }

    private string WriteSettings(string json)
    {
        var path = Path.Combine(_tempDirectory, "settings.json");
        File.WriteAllText(path, json);
        return path;
    }

    private static SettingsStore CreateStore(string path) => new(path);
}
