using System.Text.RegularExpressions;
using System.Xml.Linq;
using Woodpile.App;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

public sealed class ShortcutCatalogTests
{
    private static readonly string ViewsFolder = Path.Combine(RepositoryRoot.Locate(), "src", "Woodpile.App", "Views");

    private static readonly string MenuXaml = File.ReadAllText(Path.Combine(ViewsFolder, "MainWindow", "MainWindow.axaml"));

    private static readonly string TipSources = MenuXaml
        + File.ReadAllText(Path.Combine(ViewsFolder, "MainWindow", "MainWindow.axaml.cs"))
        + File.ReadAllText(Path.Combine(ViewsFolder, "Panes", "StatusBarView.axaml.cs"))
        + File.ReadAllText(Path.Combine(ViewsFolder, "Panes", "ChangesView.axaml"))
        + File.ReadAllText(Path.Combine(ViewsFolder, "Panes", "ChangesView.axaml.cs"))
        + File.ReadAllText(Path.Combine(ViewsFolder, "Panes", "RepositoryTabsView.axaml"))
        + File.ReadAllText(Path.Combine(ViewsFolder, "Panes", "MainToolbarView.axaml"))
        + File.ReadAllText(Path.Combine(ViewsFolder, "Panes", "MainToolbarView.axaml.cs"))
        + File.ReadAllText(Path.Combine(ViewsFolder, "Panes", "OperationBannerView.axaml"))
        + File.ReadAllText(Path.Combine(ViewsFolder, "Panes", "SidebarView.axaml"))
        + File.ReadAllText(Path.Combine(ViewsFolder, "Panes", "SidebarView.axaml.cs"))
        + File.ReadAllText(Path.Combine(ViewsFolder, "Panes", "HistoryPane.axaml"))
        + File.ReadAllText(Path.Combine(ViewsFolder, "Panes", "HistoryPane.axaml.cs"));

    private static readonly string ViewsCode = string.Concat(
        Directory.EnumerateFiles(ViewsFolder, "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText));

    private static readonly string ShortcutsSource =
        File.ReadAllText(Path.Combine(ViewsFolder, "MainWindow", "MainWindow.Shortcuts.cs"));

    public static TheoryData<string> Groups()
    {
        var data = new TheoryData<string>();
        foreach (var group in ShortcutCatalog.Groups)
        {
            data.Add(group);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Groups))]
    public void EveryGroup_HasRowsAndNoRepeatedRow(string group)
    {
        var rows = ShortcutCatalog.Entries.Where(entry => entry.Group == group).ToList();

        Assert.NotEmpty(rows);
        Assert.Equal(rows.Count, rows.Select(row => (row.Keys, row.Action)).Distinct().Count());
    }

    [Fact]
    public void EveryEntry_UsesAKnownGroup()
    {
        Assert.All(ShortcutCatalog.Entries, entry => Assert.Contains(entry.Group, ShortcutCatalog.Groups));
    }

    [Fact]
    public void EveryCommand_IsInExactlyOneEntry()
    {
        var commands = Enum.GetValues<ShortcutCommand>();
        var entries = ShortcutCatalog.Entries.Where(entry => entry.Command is not null).ToList();

        Assert.Equal(commands.Length, entries.Count);
        Assert.All(commands, command => Assert.Single(entries, entry => entry.Command == command));
    }

    [Fact]
    public void EveryCommand_HasOneHandlerCase()
    {
        var wrong = Enum.GetValues<ShortcutCommand>()
            .Where(command => Regex.Count(ShortcutsSource, $@"\bcase ShortcutCommand\.{command}\b") != 1)
            .Select(command => command.ToString())
            .ToList();

        Assert.Empty(wrong);
    }

    [Fact]
    public void LocalEntries_HaveNoCommand()
    {
        Assert.All(
            ShortcutCatalog.Entries.Where(entry => entry.Where == ShortcutCatalog.Surface.Local),
            entry => Assert.Null(entry.Command));
    }

    [Fact]
    public void CommandChords_AreUnique()
    {
        var duplicates = ShortcutCatalog.Entries
            .Where(entry => entry.Command is not null)
            .SelectMany(entry => new[] { entry.Keys, entry.Alias }.OfType<string>().Select(keys => (keys, entry.Command)))
            .GroupBy(chord => ShortcutCatalog.Normalize(chord.keys))
            .Where(group => group.Count() > 1)
            .Select(group => $"{group.Key}: {string.Join(", ", group.Select(chord => chord.Command))}")
            .ToList();

        Assert.Empty(duplicates);
    }

    [Fact]
    public void Find_ResolvesEveryCommandEntry()
    {
        foreach (var entry in ShortcutCatalog.Entries.Where(entry => entry.Command is not null))
        {
            Assert.Equal(entry.Command, ShortcutCatalog.Find(entry.Keys));
        }
    }

    [Fact]
    public void Find_MapsNormalizedChordsToCommands()
    {
        Assert.Equal(ShortcutCommand.OpenRepository, ShortcutCatalog.Find("Ctrl+T"));
        Assert.Equal(ShortcutCommand.OpenRepository, ShortcutCatalog.Find("Ctrl+O"));
        Assert.Equal(ShortcutCommand.Pull, ShortcutCatalog.Find("Ctrl+Shift+L"));
        Assert.Equal(ShortcutCommand.Pull, ShortcutCatalog.Find("Shift+Ctrl+L"));
        Assert.Equal(ShortcutCommand.UpdateAll, ShortcutCatalog.Find("Ctrl+Shift+U"));
        Assert.Equal(ShortcutCommand.LayoutBottom, ShortcutCatalog.Find("Ctrl+1"));
        Assert.Equal(ShortcutCommand.LayoutBottom, ShortcutCatalog.Find("Ctrl+D1"));
        Assert.Equal(ShortcutCommand.LayoutBottom, ShortcutCatalog.Find("Ctrl+NumPad1"));
        Assert.Equal(ShortcutCommand.LayoutRight, ShortcutCatalog.Find("Ctrl+2"));
        Assert.Equal(ShortcutCommand.LayoutOff, ShortcutCatalog.Find("Ctrl+3"));
        Assert.Equal(ShortcutCommand.Find, ShortcutCatalog.Find("Ctrl+F"));
        Assert.Equal(ShortcutCommand.Refresh, ShortcutCatalog.Find("F5"));
        Assert.Null(ShortcutCatalog.Find("Ctrl+Shift+X"));
        Assert.Null(ShortcutCatalog.Find("NumPad1"));
        Assert.Null(ShortcutCatalog.Find("Ctrl+Alt+Shift+L"));
    }

    [Fact]
    public void Normalize_OrdersModifiersAndMapsNumberKeys()
    {
        Assert.Equal("Ctrl+Shift+Alt+L", ShortcutCatalog.Normalize("Alt+Shift+Ctrl+L"));
        Assert.Equal("Ctrl+1", ShortcutCatalog.Normalize("Ctrl+NumPad1"));
        Assert.Equal("Ctrl+3", ShortcutCatalog.Normalize("Ctrl+D3"));
    }

    [Fact]
    public void RepositoryCommands_AreNotInTheTabsGroup()
    {
        var tabs = ShortcutCatalog.Entries.Where(entry => entry.Group == ShortcutCatalog.Tabs).Select(entry => entry.Action);

        Assert.DoesNotContain("Fetch", tabs);
        Assert.DoesNotContain("Pull", tabs);
        Assert.DoesNotContain("Push", tabs);
    }

    [Fact]
    public void DiffSearchShortcuts_AreInTheDiffGroup()
    {
        var entries = ShortcutCatalog.Entries.Where(entry => entry.Group == ShortcutCatalog.Diff).ToList();

        Assert.Contains(entries, entry => entry.Keys == "Ctrl+F" && entry.Action == "Find in the focused diff");
        Assert.Contains(entries, entry => entry.Keys == "Enter / Shift+Enter / F3 / Shift+F3" && entry.Action == "Next / previous diff search match");
    }

    [Fact]
    public void FindMenu_DescribesItsContext()
    {
        var entry = Assert.Single(ShortcutCatalog.Entries, entry => entry.Command == ShortcutCommand.Find);
        Assert.Equal("_Find…", entry.Menu);
        Assert.Equal("Find in the focused diff, blame file or history", entry.Action);
    }

    [Theory]
    [InlineData(ShortcutCatalog.BrowseFiles, "Ctrl+F")]
    [InlineData(ShortcutCatalog.BrowseFiles, "F3 / Shift+F3")]
    [InlineData(ShortcutCatalog.BrowseFiles, "Enter / Shift+Enter")]
    [InlineData(ShortcutCatalog.BrowseFiles, "Esc")]
    [InlineData(ShortcutCatalog.BrowseFiles, "Ctrl+W")]
    [InlineData(ShortcutCatalog.BrowseFiles, "F5")]
    [InlineData(ShortcutCatalog.History, "F2")]
    [InlineData(ShortcutCatalog.History, "Delete")]
    [InlineData(ShortcutCatalog.History, "Menu / Shift+F10")]
    [InlineData(ShortcutCatalog.Blame, "Ctrl+C")]
    [InlineData(ShortcutCatalog.Blame, "Alt+Up / Alt+Down")]
    [InlineData(ShortcutCatalog.CommandLog, "Ctrl+C")]
    [InlineData(ShortcutCatalog.CommandLog, "Ctrl+Shift+C")]
    public void LocalShortcuts_AppearInTheExpectedGroup(string group, string keys)
    {
        Assert.Contains(ShortcutCatalog.Entries, entry =>
            entry.Group == group && entry.Keys == keys && entry.Where == ShortcutCatalog.Surface.Local);
    }

    [Fact]
    public void RefreshAndBrowseModeDescriptions_NameTheirScope()
    {
        Assert.Equal("Refresh the current repository",
            Assert.Single(ShortcutCatalog.Entries, entry => entry.Command == ShortcutCommand.Refresh).Action);
        Assert.Contains("main window",
            Assert.Single(ShortcutCatalog.Entries, entry => entry.Group == ShortcutCatalog.BrowseFiles
                && entry.Keys == "Ctrl+1 / Ctrl+2 / Ctrl+3").Action, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryMenuShortcut_HasAMenuItemWithTheMatchingHeaderAndGesture()
    {
        var items = XDocument.Parse(MenuXaml).Descendants()
            .Where(element => element.Name.LocalName == "MenuItem")
            .Select(element => (Header: (string?)element.Attribute("Header"), Gesture: (string?)element.Attribute("InputGesture")))
            .ToList();
        var missing = new List<string>();
        foreach (var entry in ShortcutCatalog.Entries.Where(entry => entry.Where is ShortcutCatalog.Surface.Menu or ShortcutCatalog.Surface.MenuAndButton))
        {
            var gestures = Gestures(entry).ToList();
            var headers = (entry.Menu ?? string.Empty).Split(" / ");
            if (headers.Length != gestures.Count)
            {
                missing.Add($"{entry.Action}: menu headers do not match the keys");
                continue;
            }

            for (var index = 0; index < gestures.Count; index++)
            {
                if (!items.Contains((headers[index], gestures[index])))
                {
                    missing.Add($"{entry.Action}: {headers[index]} {gestures[index]}");
                }
            }
        }

        Assert.Empty(missing);
    }

    [Fact]
    public void EveryButtonShortcut_ShowsTheKeyInATooltip()
    {
        var missing = ShortcutCatalog.Entries
            .Where(entry => entry.Where == ShortcutCatalog.Surface.MenuAndButton)
            .Where(entry => !TipSources.Contains($"Shortcut: {entry.Keys}", StringComparison.Ordinal))
            .Select(entry => $"{entry.Action}: {entry.Keys}")
            .ToList();

        Assert.Empty(missing);
    }

    [Fact]
    public void EveryContextMenuShortcut_HasAKeyGestureWithTheSameKeyAndModifiers()
    {
        var missing = new List<string>();
        foreach (var entry in ShortcutCatalog.Entries.Where(entry => entry.Where == ShortcutCatalog.Surface.ContextMenu))
        {
            var parts = entry.Keys.Split('+');
            var shift = parts.Contains("Shift") ? @"\s*\|\s*KeyModifiers\.Shift" : string.Empty;
            var pattern = $@"new KeyGesture\(Key\.{parts[^1]},\s*Shortcuts\.PlatformModifier{shift}\)";
            if (!Regex.IsMatch(ViewsCode, pattern))
            {
                missing.Add($"{entry.Action}: {entry.Keys}");
            }
        }

        Assert.Empty(missing);
    }

    private static IEnumerable<string> Gestures(ShortcutCatalog.Entry entry) =>
        entry.Keys.Split(" / ").Select(key => Regex.Replace(key, @"\+(\d)$", "+D$1"));
}
