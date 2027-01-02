using System.Reflection;
using System.Text.Json.Nodes;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.Platform.Shell;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

public sealed class MainWindowViewModelSettingsTests : IDisposable
{
    // Text that the view model does not normalize away. Other text settings get "test-<name>".
    private static readonly Dictionary<string, string> AllowedText = new()
    {
        ["Layout.Mode"] = "Right",
        ["Sidebar.Mode"] = "AutoHide",
        ["Ui.Theme"] = "Dark",
        ["Ui.Accent"] = "#123456",
        ["Ui.UiFontWeight"] = "Bold",
        ["Ui.DiffFontWeight"] = "Bold",
        ["Ui.DiffViewMode"] = "SideBySide",
        ["Ui.ImageDiffMode"] = "Swipe",
        ["Ui.SyntaxThemeLight"] = "AtomOneLight",
        ["Ui.SyntaxThemeDark"] = "Dracula",
        ["Repositories.PullBehavior"] = "rebase",
    };

    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-settings-").FullName;

    public void Dispose() => TestDirectory.Delete(_folder);

    // Both cases are needed: a value that LoadPreferences skips is lost only when it differs from the start value
    // of the view model, and that start value is not always the default of the settings.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LoadThenSave_KeepsEveryValue(bool changeValues)
    {
        var settings = new Settings();
        settings.Repositories[Path.Combine(_folder, "repo")] = new Settings.RepositorySettings();
        if (changeValues)
        {
            ChangeValues(settings, string.Empty);
        }

        var path = Path.Combine(_folder, "settings.json");
        new SettingsStore(path).Save(settings);
        var before = JsonNode.Parse(File.ReadAllText(path));

        var viewModel = new MainWindowViewModel(
            new SettingsStore(path), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);
        viewModel.LoadPreferences();
        ForgetLoadedValues(viewModel);
        File.Delete(path);
        viewModel.PersistPreferences();

        var differences = new List<string>();
        Compare(string.Empty, before, JsonNode.Parse(File.ReadAllText(path)), differences);
        Assert.True(differences.Count == 0, "A load and a save changed: " + string.Join(", ", differences));
    }

    [Fact]
    public void RowHighlight_WithoutASettingsFile_IsOffInTheViewModelAndTheDialog()
    {
        var viewModel = new MainWindowViewModel(
            new SettingsStore(Path.Combine(_folder, "settings.json")), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);

        Assert.False(viewModel.HighlightRows);
        viewModel.LoadPreferences();
        Assert.False(viewModel.CreateSettingsDialogResult(null).HighlightRows);
    }

    [Fact]
    public void TurnOffCloseQuestion_SurvivesACancelledSettingsDialog()
    {
        var path = Path.Combine(_folder, "settings.json");
        var viewModel = new MainWindowViewModel(
            new SettingsStore(path), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);
        viewModel.LoadPreferences();
        var session = viewModel.BeginSettingsPreview(null, _ => { });

        viewModel.TurnOffCloseQuestion();
        session.Cancel();

        Assert.False(viewModel.ConfirmClose);
        Assert.True(viewModel.ConfirmCloseTab);
        var saved = new SettingsStore(path).Load();
        Assert.False(saved.General.ConfirmClose);
        Assert.True(saved.General.ConfirmCloseTab);
    }

    [Fact]
    public void TurnOffCloseTabQuestion_SurvivesACancelledSettingsDialog()
    {
        var path = Path.Combine(_folder, "settings.json");
        var viewModel = new MainWindowViewModel(
            new SettingsStore(path), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);
        viewModel.LoadPreferences();
        var session = viewModel.BeginSettingsPreview(null, _ => { });

        viewModel.TurnOffCloseTabQuestion();
        session.Cancel();

        Assert.True(viewModel.ConfirmClose);
        Assert.False(viewModel.ConfirmCloseTab);
        var saved = new SettingsStore(path).Load();
        Assert.True(saved.General.ConfirmClose);
        Assert.False(saved.General.ConfirmCloseTab);
    }

    [Fact]
    public void TurningTheCloseQuestionsBackOn_SavesTheChoice()
    {
        var path = Path.Combine(_folder, "settings.json");
        var viewModel = new MainWindowViewModel(
            new SettingsStore(path), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);
        viewModel.LoadPreferences();
        viewModel.TurnOffCloseQuestion();
        viewModel.TurnOffCloseTabQuestion();
        var session = viewModel.BeginSettingsPreview(null, _ => { });

        session.Accept(session.Snapshot with { ConfirmClose = true, ConfirmCloseTab = true });

        Assert.True(viewModel.ConfirmClose);
        Assert.True(viewModel.ConfirmCloseTab);
        var saved = new SettingsStore(path).Load();
        Assert.True(saved.General.ConfirmClose);
        Assert.True(saved.General.ConfirmCloseTab);
    }

    [Fact]
    public void SavedDiffOption_LoadsAtStart()
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, """{ "ui": { "diffIgnoreWhitespace": true } }""");
        var viewModel = new MainWindowViewModel(
            new SettingsStore(path), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);

        viewModel.LoadPreferences();

        Assert.True(viewModel.Diff.IgnoreWhitespaceChanges);
        Assert.False(viewModel.Diff.IgnoreLineEndingChanges);
        Assert.False(viewModel.Diff.CompactLineHeight);
        Assert.Equal(DiffWhitespace.IgnoreAll, viewModel.Diff.Whitespace);
    }

    [Fact]
    public void CompactDiffOption_LoadsAndSavesAtOnce()
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, """{ "ui": { "diffCompactLineHeight": true } }""");
        var viewModel = new MainWindowViewModel(
            new SettingsStore(path), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);

        viewModel.LoadPreferences();

        Assert.True(viewModel.Diff.CompactLineHeight);
        viewModel.Diff.CompactLineHeight = false;
        Assert.False(new SettingsStore(path).Load().Ui.DiffCompactLineHeight);
        viewModel.Diff.CompactLineHeight = true;
        Assert.True(new SettingsStore(path).Load().Ui.DiffCompactLineHeight);
    }

    [Fact]
    public void AChangedDiffViewOrOption_IsSavedAtOnce()
    {
        var path = Path.Combine(_folder, "settings.json");
        var viewModel = new MainWindowViewModel(
            new SettingsStore(path), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);
        viewModel.LoadPreferences();

        viewModel.Diff.Mode = DiffViewMode.SideBySide;
        Assert.Equal("SideBySide", new SettingsStore(path).Load().Ui.DiffViewMode);

        viewModel.Diff.ImageMode = ImageDiffMode.OnionSkin;
        Assert.Equal("OnionSkin", new SettingsStore(path).Load().Ui.ImageDiffMode);

        viewModel.Diff.IgnoreLineEndingChanges = true;
        Assert.True(new SettingsStore(path).Load().Ui.DiffIgnoreLineEndings);

        viewModel.Diff.ShowHiddenChanges();
        Assert.False(new SettingsStore(path).Load().Ui.DiffIgnoreLineEndings);
    }

    [Theory]
    [InlineData("red", "#FF0000")]
    [InlineData("#abc", "#AABBCC")]
    [InlineData("not a color", "System")]
    public void ASavedAccent_IsNormalized(string saved, string expected)
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, $$"""{ "ui": { "accent": "{{saved}}" } }""");
        var viewModel = new MainWindowViewModel(
            new SettingsStore(path), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);

        viewModel.LoadPreferences();

        Assert.Equal(expected, viewModel.Accent);
    }

    [Fact]
    public void BrowserHistoryFirstParent_LoadsAndSavesAtOnce()
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, """{ "ui": { "browserHistoryFirstParent": true } }""");
        var viewModel = new MainWindowViewModel(
            new SettingsStore(path), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);

        viewModel.LoadPreferences();

        var dependencies = viewModel.CreateBrowserDependencies();
        Assert.True(dependencies.HistoryFirstParent);

        dependencies.SaveHistoryFirstParent!(false);
        Assert.False(new SettingsStore(path).Load().Ui.BrowserHistoryFirstParent);
        Assert.False(viewModel.CreateBrowserDependencies().HistoryFirstParent);

        dependencies.SaveHistoryFirstParent!(true);
        Assert.True(new SettingsStore(path).Load().Ui.BrowserHistoryFirstParent);
        Assert.True(viewModel.CreateBrowserDependencies().HistoryFirstParent);
    }

    [Fact]
    public void BrowserDependencies_ShareTheMainWindowDiffAndSyntax()
    {
        var path = Path.Combine(_folder, "settings.json");
        var viewModel = new MainWindowViewModel(
            new SettingsStore(path), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);
        viewModel.LoadPreferences();

        var first = viewModel.CreateBrowserDependencies();
        var second = viewModel.CreateBrowserDependencies();
        Assert.Same(viewModel.Diff, first.Diff);
        Assert.Same(viewModel.Diff, second.Diff);
        Assert.Same(first.Syntax, second.Syntax);

        first.Diff.Mode = DiffViewMode.SideBySide;
        first.Diff.Font = new FontSelection("Arial", 16, FontSelection.ParseWeight("Normal"));
        Assert.Equal(DiffViewMode.SideBySide, viewModel.Diff.Mode);
        Assert.Equal(16, second.Diff.Font.Size);
        Assert.Equal("Arial", second.Diff.Font.Family);
    }

    [Theory]
    [InlineData("{}", 5, 7, 20, 10)]
    [InlineData("""{ "snapshots": null }""", 5, 7, 20, 10)]
    [InlineData("""{ "snapshots": { "autoMinutes": 0, "keepDays": 30 } }""", 0, 30, 20, 10)]
    [InlineData("""{ "snapshots": { "autoMinutes": -1, "keepDays": 0, "keepCount": 0, "maxFileMegabytes": 5000 } }""", 0, 1, 1, 100)]
    public void Snapshots_AreReadWithDefaultsAndLimits(string json, int minutes, int days, int count, int megabytes)
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, json);
        var viewModel = new MainWindowViewModel(
            new SettingsStore(path), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);

        viewModel.LoadPreferences();

        Assert.Equal(new SnapshotPreferences(minutes, days, count, megabytes), viewModel.CreateSettingsDialogResult(null).Snapshots);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Snapshots_AreSavedOnlyAfterOk(bool accept)
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, """{ "snapshots": { "autoMinutes": 3, "unknownSnapshotField": true } }""");
        var viewModel = new MainWindowViewModel(
            new SettingsStore(path), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);
        viewModel.LoadPreferences();
        var session = viewModel.BeginSettingsPreview(null, _ => { });
        var changed = new SnapshotPreferences(15, 14, 50, 25);

        var edited = viewModel.CreateSettingsDialogResult(null) with { Snapshots = changed };

        session.Change(edited);
        if (accept)
        {
            session.Accept(edited);
        }
        else
        {
            session.Cancel();
        }

        var saved = new SettingsStore(path).Load().Snapshots;
        var expected = accept ? changed : new SnapshotPreferences(3, 7, 20, 10);
        Assert.Equal(expected, SnapshotPreferences.From(saved));
        Assert.Equal(expected, viewModel.Snapshots);
        Assert.Contains("unknownSnapshotField", File.ReadAllText(path));
    }

    [Fact]
    public void AnUnknownSyntaxTheme_IsTheDefaultInTheDialog()
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, """{ "ui": { "syntaxThemeLight": "Nope", "syntaxThemeDark": null } }""");
        var viewModel = new MainWindowViewModel(
            new SettingsStore(path), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);

        viewModel.LoadPreferences();

        var syntax = viewModel.CreateSettingsDialogResult(null).Syntax;
        Assert.Equal(("LightPlus", "DarkPlus"), (syntax.LightTheme, syntax.DarkTheme));
    }

    [Theory]
    [InlineData(-3, 1)]
    [InlineData(0, 1)]
    [InlineData(25, 25)]
    [InlineData(500, 50)]
    public void ASyntaxFileSizeOutOfRange_IsClamped(int saved, int expected)
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, $$"""{ "ui": { "syntaxMaxFileMegabytes": {{saved}} } }""");
        var viewModel = new MainWindowViewModel(
            new SettingsStore(path), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);

        viewModel.LoadPreferences();

        Assert.Equal(expected, viewModel.CreateSettingsDialogResult(null).Syntax.MaxFileMegabytes);
    }

    [Fact]
    public void ChangingPushTrack_UpdatesTheLoadedSectionAndSaves()
    {
        var path = Path.Combine(_folder, "settings.json");
        var viewModel = new MainWindowViewModel(
            new SettingsStore(path), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);
        viewModel.LoadPreferences();

        viewModel.PushTrack = false;

        var field = typeof(MainWindowViewModel).GetField("_loadedSettings", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var loaded = (Settings)field.GetValue(viewModel)!;
        Assert.False(loaded.Push.Track);
        Assert.False(new SettingsStore(path).Load().Push.Track);
    }

    [Fact]
    public void Load_NoncanonicalSettings_NormalizesTheStoredSections()
    {
        var path = Path.Combine(_folder, "settings.json");
        new SettingsStore(path).Save(new Settings
        {
            Fetch = new()
            {
                FromAllRemotes = false,
                Prune = false,
                AllTags = false,
                OverwriteTags = true,
            },
            Pull = new()
            {
                Remote = "  upstream  ",
                CommitMerged = false,
                IncludeMessages = true,
                NoFastForward = true,
                Rebase = true,
            },
            Push = new()
            {
                Remote = "  fork  ",
                Track = false,
                AllTags = true,
                Force = true,
            },
            Commit = new()
            {
                ShowColumnGuide = false,
                GuideColumn = 5,
                PushAfterCommit = true,
            },
            Ui = new()
            {
                Theme = "Darkest",
                Accent = "not a color",
                UiFontFamily = "  Arial  ",
                UiFontSize = 99,
                UiFontWeight = "bold",
                DiffFontFamily = "  ",
                DiffFontSize = 3,
                DiffFontWeight = "italic",
                DiffViewMode = "sidebyside",
                ImageDiffMode = "onionskin",
                DiffIgnoreLineEndings = true,
                DiffIgnoreWhitespace = true,
                DiffCompactLineHeight = true,
                ShowFullOutput = true,
                BrowserTreeWidth = -10,
                BrowserHistoryFirstParent = true,
                BranchesAsTree = false,
                FilesAsTree = false,
                HighlightRows = true,
                HighlightSyntax = false,
                SyntaxMaxFileMegabytes = 500,
                SyntaxThemeLight = "lightplus",
                SyntaxThemeDark = "nope",
            },
            Layout = new()
            {
                Mode = "Sideways",
                HistoryHeight = 1,
                FilesWidth = -5,
                RightDetailsWidth = 50,
                RightFilesHeight = 0,
                OffFilesWidth = 100,
                ChangesListWidth = -1,
                CommitHeaderHeight = -7,
                HistoryColumns = new()
                {
                    Graph = 40,
                    Author = 12,
                    Date = -4,
                    Commit = 5,
                },
            },
        });
        var viewModel = new MainWindowViewModel(
            new SettingsStore(path), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);

        viewModel.LoadPreferences();
        viewModel.PersistPreferences();

        var saved = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal("System", saved["ui"]!["theme"]!.GetValue<string>());
        Assert.Equal("System", saved["ui"]!["accent"]!.GetValue<string>());
        Assert.Equal("Arial", saved["ui"]!["uiFontFamily"]!.GetValue<string>());
        Assert.Equal(Settings.UiSettings.DefaultUiFontSize, saved["ui"]!["uiFontSize"]!.GetValue<double>());
        Assert.Equal("Bold", saved["ui"]!["uiFontWeight"]!.GetValue<string>());
        Assert.Equal(Settings.UiSettings.DefaultDiffFontFamily, saved["ui"]!["diffFontFamily"]!.GetValue<string>());
        Assert.Equal(Settings.UiSettings.DefaultDiffFontSize, saved["ui"]!["diffFontSize"]!.GetValue<double>());
        Assert.Equal("Normal", saved["ui"]!["diffFontWeight"]!.GetValue<string>());
        Assert.Equal("SideBySide", saved["ui"]!["diffViewMode"]!.GetValue<string>());
        Assert.Equal("OnionSkin", saved["ui"]!["imageDiffMode"]!.GetValue<string>());
        Assert.True(saved["ui"]!["diffIgnoreLineEndings"]!.GetValue<bool>());
        Assert.True(saved["ui"]!["diffIgnoreWhitespace"]!.GetValue<bool>());
        Assert.True(saved["ui"]!["diffCompactLineHeight"]!.GetValue<bool>());
        Assert.True(saved["ui"]!["showFullOutput"]!.GetValue<bool>());
        Assert.Equal(0, saved["ui"]!["browserTreeWidth"]!.GetValue<double>());
        Assert.True(saved["ui"]!["browserHistoryFirstParent"]!.GetValue<bool>());
        Assert.False(saved["ui"]!["branchesAsTree"]!.GetValue<bool>());
        Assert.False(saved["ui"]!["filesAsTree"]!.GetValue<bool>());
        Assert.True(saved["ui"]!["highlightRows"]!.GetValue<bool>());
        Assert.False(saved["ui"]!["highlightSyntax"]!.GetValue<bool>());
        Assert.Equal(Settings.UiSettings.MaxSyntaxMaxFileMegabytes, saved["ui"]!["syntaxMaxFileMegabytes"]!.GetValue<int>());
        Assert.Equal("LightPlus", saved["ui"]!["syntaxThemeLight"]!.GetValue<string>());
        Assert.Equal("DarkPlus", saved["ui"]!["syntaxThemeDark"]!.GetValue<string>());

        Assert.Equal(Settings.LayoutSettings.DefaultMode, saved["layout"]!["mode"]!.GetValue<string>());
        Assert.Equal(LayoutLimits.HistoryMinHeight, saved["layout"]!["historyHeight"]!.GetValue<double>());
        Assert.Equal(Settings.LayoutSettings.DefaultFilesWidth, saved["layout"]!["filesWidth"]!.GetValue<double>());
        Assert.Equal(LayoutLimits.RightDetailsMinWidth, saved["layout"]!["rightDetailsWidth"]!.GetValue<double>());
        Assert.Equal(Settings.LayoutSettings.DefaultRightFilesHeight, saved["layout"]!["rightFilesHeight"]!.GetValue<double>());
        Assert.Equal(LayoutLimits.FilesMinWidth, saved["layout"]!["offFilesWidth"]!.GetValue<double>());
        Assert.Equal(Settings.LayoutSettings.DefaultChangesListWidth, saved["layout"]!["changesListWidth"]!.GetValue<double>());
        Assert.Equal(0, saved["layout"]!["commitHeaderHeight"]!.GetValue<double>());
        Assert.Equal(Settings.LayoutSettings.HistoryColumnSettings.DefaultGraph, saved["layout"]!["historyColumns"]!["graph"]!.GetValue<double>());
        Assert.Equal(Settings.LayoutSettings.HistoryColumnSettings.DefaultAuthor, saved["layout"]!["historyColumns"]!["author"]!.GetValue<double>());
        Assert.Equal(Settings.LayoutSettings.HistoryColumnSettings.DefaultDate, saved["layout"]!["historyColumns"]!["date"]!.GetValue<double>());
        Assert.Equal(Settings.LayoutSettings.HistoryColumnSettings.DefaultCommit, saved["layout"]!["historyColumns"]!["commit"]!.GetValue<double>());

        Assert.Equal(Settings.CommitSettings.DefaultGuideColumn, saved["commit"]!["guideColumn"]!.GetValue<int>());
        Assert.False(saved["commit"]!["showColumnGuide"]!.GetValue<bool>());
        Assert.True(saved["commit"]!["pushAfterCommit"]!.GetValue<bool>());

        Assert.False(saved["fetch"]!["fromAllRemotes"]!.GetValue<bool>());
        Assert.False(saved["fetch"]!["prune"]!.GetValue<bool>());
        Assert.False(saved["fetch"]!["allTags"]!.GetValue<bool>());
        Assert.True(saved["fetch"]!["overwriteTags"]!.GetValue<bool>());
        Assert.Equal("  upstream  ", saved["pull"]!["remote"]!.GetValue<string>());
        Assert.True(saved["pull"]!["rebase"]!.GetValue<bool>());
        Assert.Equal("  fork  ", saved["push"]!["remote"]!.GetValue<string>());
        Assert.False(saved["push"]!["track"]!.GetValue<bool>());
        Assert.True(saved["push"]!["allTags"]!.GetValue<bool>());
        Assert.True(saved["push"]!["force"]!.GetValue<bool>());
    }

    [Fact]
    public void RuntimeLayoutValues_AreKeptAsSet()
    {
        var path = Path.Combine(_folder, "settings.json");
        var viewModel = new MainWindowViewModel(
            new SettingsStore(path), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);
        viewModel.LoadPreferences();

        viewModel.HistoryHeight = 1;
        viewModel.FilesWidth = 1;
        viewModel.RightDetailsWidth = 1;
        viewModel.RightFilesHeight = 1;
        viewModel.OffFilesWidth = 1;
        viewModel.ChangesListWidth = 1;
        viewModel.CommitHeaderHeight = -1;
        viewModel.UpdateHistoryColumnWidths(new HistoryColumnWidths
        {
            GraphWidth = 40,
            AuthorWidth = 40,
            DateWidth = 40,
            CommitWidth = 40,
        });

        Assert.Equal(1, viewModel.HistoryHeight);
        Assert.Equal(1, viewModel.FilesWidth);
        Assert.Equal(1, viewModel.RightDetailsWidth);
        Assert.Equal(1, viewModel.RightFilesHeight);
        Assert.Equal(1, viewModel.OffFilesWidth);
        Assert.Equal(1, viewModel.ChangesListWidth);
        Assert.Equal(-1, viewModel.CommitHeaderHeight);
        Assert.Equal(40, viewModel.HistoryAuthorColumnWidth);
        Assert.Equal(40, viewModel.HistoryDateColumnWidth);
        Assert.Equal(40, viewModel.HistoryCommitColumnWidth);
    }

    [Fact]
    public void NewViewModel_StartsWithTheDefaultsOfTheSettings()
    {
        var defaultsPath = Path.Combine(_folder, "defaults.json");
        new SettingsStore(defaultsPath).Save(new Settings());
        var path = Path.Combine(_folder, "settings.json");
        var viewModel = new MainWindowViewModel(
            new SettingsStore(path), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);

        viewModel.PersistPreferences();

        var differences = new List<string>();
        Compare(string.Empty, JsonNode.Parse(File.ReadAllText(defaultsPath)), JsonNode.Parse(File.ReadAllText(path)), differences);
        Assert.True(differences.Count == 0, "A new view model differs from the defaults: " + string.Join(", ", differences));
    }

    // The view model saves into the object that it loaded, so a value that SaveSettings skips would stay in it.
    // The new object keeps only what the view model does not write here.
    private static void ForgetLoadedValues(MainWindowViewModel viewModel)
    {
        var field = typeof(MainWindowViewModel).GetField("_loadedSettings", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var loaded = (Settings)field.GetValue(viewModel)!;
        field.SetValue(viewModel, new Settings
        {
            // Not written while the tabs of the last session still open.
            ActiveRepository = loaded.ActiveRepository,
            Fetch = loaded.Fetch,
            Pull = loaded.Pull,
            Push = loaded.Push,
            Commit = loaded.Commit,
            Ui = loaded.Ui,
            Layout = loaded.Layout,
        });
    }

    // Reflection is fine here: the tests are not published with Native AOT.
    private static void ChangeValues(object section, string name)
    {
        foreach (var property in section.GetType().GetProperties().Where(property => property.CanWrite))
        {
            var key = name.Length == 0 ? property.Name : $"{name}.{property.Name}";
            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            var value = property.GetValue(section);
            if (type == typeof(bool))
            {
                property.SetValue(section, !(bool)value!);
            }
            else if (type == typeof(int))
            {
                property.SetValue(section, (value as int? ?? 0) + 7);
            }
            else if (type == typeof(double))
            {
                // A window without a saved size needs one above the minimum.
                property.SetValue(section, value is double number ? number + 7 : 900d);
            }
            else if (type == typeof(string))
            {
                property.SetValue(section, AllowedText.GetValueOrDefault(key, $"test-{property.Name}"));
            }
            else if (value is Dictionary<string, Settings.RepositorySettings> repositories)
            {
                foreach (var repository in repositories.Values)
                {
                    ChangeValues(repository, key);
                }
            }
            else if (type.DeclaringType is not null && value is not null)
            {
                ChangeValues(value, key);
            }
            else if (!type.IsGenericType)
            {
                Assert.Fail($"The test cannot change the setting {key} of type {type.Name}.");
            }
        }
    }

    private static void Compare(string name, JsonNode? before, JsonNode? after, List<string> differences)
    {
        if (before is JsonObject first && after is JsonObject second)
        {
            foreach (var key in first.Select(pair => pair.Key).Union(second.Select(pair => pair.Key)))
            {
                Compare(name.Length == 0 ? key : $"{name}.{key}", first[key], second[key], differences);
            }
        }
        else if (!JsonNode.DeepEquals(before, after))
        {
            differences.Add($"{name} ({before?.ToJsonString() ?? "null"} to {after?.ToJsonString() ?? "null"})");
        }
    }
}
