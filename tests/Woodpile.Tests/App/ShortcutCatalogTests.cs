using System.Text.RegularExpressions;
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

    [Fact]
    public void Groups_FollowTheShortcutsWindowLayout()
    {
        Assert.Equal(
            ["Tabs", "Repository", "Changes", "History", "View", "Diff", "Browse files window"],
            ShortcutCatalog.Groups);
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
    public void EveryMenuShortcut_HasAMenuItemWithTheSameGesture()
    {
        var missing = new List<string>();
        foreach (var entry in ShortcutCatalog.Entries.Where(entry => entry.Where is ShortcutCatalog.Surface.Menu or ShortcutCatalog.Surface.MenuAndButton))
        {
            foreach (var gesture in Gestures(entry))
            {
                if (!MenuXaml.Contains($"InputGesture=\"{gesture}\"", StringComparison.Ordinal))
                {
                    missing.Add($"{entry.Action}: {gesture}");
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
            .Where(entry => !TipSources.Contains($"Shortcut: {entry.Keys}\"", StringComparison.Ordinal))
            .Select(entry => $"{entry.Action}: {entry.Keys}")
            .ToList();

        Assert.Empty(missing);
    }

    [Fact]
    public void EveryContextMenuShortcut_HasAKeyGestureOnAMenuItem()
    {
        var missing = new List<string>();
        foreach (var entry in ShortcutCatalog.Entries.Where(entry => entry.Where == ShortcutCatalog.Surface.ContextMenu))
        {
            var key = entry.Keys[(entry.Keys.LastIndexOf('+') + 1)..];
            if (!Regex.IsMatch(ViewsCode, $@"KeyGesture\(Key\.{key}\b"))
            {
                missing.Add($"{entry.Action}: {entry.Keys}");
            }
        }

        Assert.Empty(missing);
    }

    private static IEnumerable<string> Gestures(ShortcutCatalog.Entry entry) =>
        entry.Keys.Split(" / ").Select(key => Regex.Replace(key, @"\+(\d)$", "+D$1"));
}
