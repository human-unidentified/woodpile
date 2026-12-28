using System.Text.RegularExpressions;
using System.Xml.Linq;
using Woodpile.App;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

public sealed class ShortcutCatalogTests
{
    private static readonly string ViewsFolder = Path.Combine(RepositoryRoot.Locate(), "src", "Woodpile.App", "Views");

    private static readonly string MenuXaml = File.ReadAllText(Path.Combine(ViewsFolder, "MainWindow.axaml"));

    private static readonly string TipSources = MenuXaml
        + File.ReadAllText(Path.Combine(ViewsFolder, "MainWindow.axaml.cs"));

    private static readonly string ViewsCode = string.Concat(
        Directory.EnumerateFiles(ViewsFolder, "*.cs").Select(File.ReadAllText));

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
        Assert.Contains(entries, entry => entry.Keys == "Enter / Shift+Enter" && entry.Action == "Next / previous diff search match");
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
