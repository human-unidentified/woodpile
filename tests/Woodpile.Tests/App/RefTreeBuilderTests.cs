using System.Diagnostics;
using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class RefTreeBuilderTests
{
    private static readonly IReadOnlySet<string> NoCurrent = new HashSet<string>();

    private static IReadOnlyList<RefTreeRow> Build(
        IEnumerable<string> names,
        RefTreeSection section = RefTreeSection.Heads,
        bool asTree = true,
        string filter = "",
        IReadOnlySet<string>? current = null,
        Func<SidebarFolderKey, bool?>? saved = null,
        IReadOnlySet<SidebarFolderKey>? collapsedWhileFiltering = null) =>
        RefTreeBuilder.Build(names, section, asTree, filter, current ?? NoCurrent, saved ?? (_ => null), collapsedWhileFiltering);

    private static SidebarFolderKey Key(RefTreeSection section, string path) => new(section, path);

    private static string[] Describe(IEnumerable<RefTreeRow> rows) =>
        rows.Select(r => $"{new string(' ', r.Depth)}{r.Label}{(r.Kind == RefTreeRowKind.Folder ? "/" : "")}").ToArray();

    [Theory]
    [InlineData("feature")]
    [InlineData("feature/api")]
    public void Build_OfOneFolder_EqualsTheSameRangeOfTheFullBuild(string folder)
    {
        string[] names = ["main", "feature/x", "feature/api/b", "feature/api/a", "feature/api/v2/c", "features/y", "feature"];

        var full = Build(names, saved: _ => true).ToList();
        var own = Build(names.Where(name => name.StartsWith(folder + "/", StringComparison.Ordinal)), saved: _ => true).ToList();

        var key = Key(RefTreeSection.Heads, folder);
        var start = own.FindIndex(row => row.FolderKey == key) + 1;
        var fullStart = full.FindIndex(row => row.FolderKey == key) + 1;
        var expected = full.Skip(fullStart).TakeWhile(row => row.Depth > full[fullStart - 1].Depth);
        Assert.Equal(expected, own.Skip(start));
    }

    [Fact]
    public void Build_PutsFoldersBeforeLeavesWithoutTrailingSlash()
    {
        var rows = Build(["main", "feature/b", "feature/a"]);

        Assert.Equal(["feature/", " a", " b", "main"], Describe(rows));
        Assert.Equal("feature", rows[0].Label);
        Assert.Equal("heads/feature", rows[0].FolderKey?.Format());
        Assert.Equal(Key(RefTreeSection.Heads, "feature"), rows[0].FolderKey);
        Assert.Equal("feature/a", rows[1].FullName);
        Assert.Null(rows[1].FolderKey);
    }

    [Fact]
    public void Build_NestedFolderCollapsed_HidesContentAndKeepsChildState()
    {
        var names = new[] { "a/b/c", "a/d" };
        var saved = new Dictionary<SidebarFolderKey, bool?>
        {
            [Key(RefTreeSection.Heads, "a")] = false,
            [Key(RefTreeSection.Heads, "a/b")] = false,
        };

        Assert.Equal(["a/"], Describe(Build(names, saved: k => saved.GetValueOrDefault(k))));

        saved[Key(RefTreeSection.Heads, "a")] = true;
        Assert.Equal(["a/", " b/", " d"], Describe(Build(names, saved: k => saved.GetValueOrDefault(k))));

        saved[Key(RefTreeSection.Heads, "a/b")] = true;
        Assert.Equal(["a/", " b/", "  c", " d"], Describe(Build(names, saved: k => saved.GetValueOrDefault(k))));
    }

    [Fact]
    public void Build_Remotes_UsesRemoteNameAsRootAndExpandsOnlyRoots()
    {
        var names = new[] { "origin/main", "origin/feature/x", "upstream/main" };

        var rows = Build(names, RefTreeSection.Remotes);

        Assert.Equal(["origin/", " feature/", " main", "upstream/", " main"], Describe(rows));
        Assert.Equal("remotes/origin/feature", rows[1].FolderKey?.Format());
        Assert.Equal(Key(RefTreeSection.Remotes, "origin/feature"), rows[1].FolderKey);
        Assert.False(rows[1].IsExpanded);
    }

    [Fact]
    public void Build_DefaultsPerSection()
    {
        Assert.True(Build(["a/b"], RefTreeSection.Heads)[0].IsExpanded);
        Assert.False(Build(["a/b"], RefTreeSection.Tags)[0].IsExpanded);
        Assert.Equal(["release/"], Describe(Build(["release/1", "v1"], RefTreeSection.Tags).Take(1)));
        Assert.Equal(2, Build(["release/1", "v1"], RefTreeSection.Tags).Count);
    }

    [Fact]
    public void Build_SavedStateOverridesDefault()
    {
        var tags = Build(["release/1"], RefTreeSection.Tags, saved: k => k == Key(RefTreeSection.Tags, "release") ? true : null);
        var heads = Build(["release/1"], saved: k => k == Key(RefTreeSection.Heads, "release") ? false : null);

        Assert.Equal(["release/", " 1"], Describe(tags));
        Assert.Equal(["release/"], Describe(heads));
    }

    [Fact]
    public void Build_TagWithoutSlash_StaysAtRoot()
    {
        var rows = Build(["v1.2.3", "release/12.1"], RefTreeSection.Tags);

        Assert.Equal(["release/", "v1.2.3"], Describe(rows));
        Assert.Equal(0, rows[1].Depth);
    }

    [Fact]
    public void Build_Filter_ShowsMatchingLeavesAndTheirExpandedFolders()
    {
        var names = new[] { "feature/Alpha", "feature/beta", "docs/alpha-notes", "main" };

        var rows = Build(names, RefTreeSection.Tags, filter: "ALPHA", saved: _ => false);

        Assert.Equal(["docs/", " alpha-notes", "feature/", " Alpha"], Describe(rows));
    }

    [Fact]
    public void Build_Filter_MatchesTheFullName()
    {
        var rows = Build(["feature/a", "feature/b", "other/a"], filter: "feature/");

        Assert.Equal(["feature/", " a", " b"], Describe(rows));
    }

    [Fact]
    public void Build_Filter_TemporarilyCollapsedFolderHidesItsLeaves()
    {
        var rows = Build(["feature/a", "docs/b"], filter: "a", collapsedWhileFiltering: new HashSet<SidebarFolderKey> { Key(RefTreeSection.Heads, "feature") });

        Assert.Equal(["feature/"], Describe(rows));
        Assert.False(rows[0].IsExpanded);
    }

    [Fact]
    public void Build_FolderNamesDifferingByCase_AreTwoFoldersEachOnce()
    {
        var rows = Build(["Feature/a", "feature/b", "Feature/c"]);

        Assert.Equal(["Feature/", " a", " c", "feature/", " b"], Describe(rows));
    }

    [Fact]
    public void Build_SortsIgnoringCaseThenWithCase()
    {
        Assert.Equal(["a", "B", "c"], Describe(Build(["c", "B", "a"])));
        Assert.Equal(["A", "a"], Describe(Build(["a", "A"])));
    }

    [Fact]
    public void Build_Flat_ReturnsFullNamesAtDepthZero()
    {
        var rows = Build(["main", "feature/b", "feature/a"], asTree: false);

        Assert.Equal(["feature/a", "feature/b", "main"], rows.Select(r => r.Label));
        Assert.All(rows, r =>
        {
            Assert.Equal(RefTreeRowKind.Leaf, r.Kind);
            Assert.Equal(0, r.Depth);
            Assert.Equal(r.Label, r.FullName);
        });
    }

    [Fact]
    public void Build_Flat_AppliesFilter()
    {
        var rows = Build(["main", "feature/a"], asTree: false, filter: "fea");

        Assert.Equal(["feature/a"], rows.Select(r => r.Label));
    }

    [Fact]
    public void Build_CollapsedFolderWithCurrentRef_ContainsCurrent()
    {
        var current = new HashSet<string> { "a/b/main" };
        var names = new[] { "a/b/main", "a/other", "z" };

        var collapsed = Build(names, current: current, saved: _ => false);
        var expanded = Build(names, current: current);

        Assert.True(collapsed[0].ContainsCurrent);
        Assert.DoesNotContain(expanded, r => r.ContainsCurrent);
    }

    [Fact]
    public void Build_CollapsedFolderWithoutCurrentRef_DoesNotContainCurrent()
    {
        var rows = Build(["a/x", "b/y"], current: new HashSet<string> { "b/y" }, saved: _ => false);

        Assert.False(rows[0].ContainsCurrent);
        Assert.True(rows[1].ContainsCurrent);
    }

    [Fact]
    public void Build_IgnoresEmptyAndDuplicateNames()
    {
        Assert.Equal(["a"], Describe(Build(["a", "", "a"])));
        Assert.Empty(Build([]));
    }

    [Fact]
    public void Build_NamesWithSpacesAndCyrillic()
    {
        var rows = Build(["фича/новая задача", "feature/my branch"]);

        Assert.Equal(["feature/", " my branch", "фича/", " новая задача"], Describe(rows));
    }

    [Fact]
    public void FolderKeysOf_ReturnsEveryFolderOfTheLeaf()
    {
        Assert.Equal(["remotes/origin", "remotes/origin/users", "remotes/origin/users/ann"],
            RefTreeBuilder.FolderKeysOf("origin/users/ann/topic", RefTreeSection.Remotes).Select(key => key.Format()));
        Assert.Empty(RefTreeBuilder.FolderKeysOf("main", RefTreeSection.Heads));
    }

    [Fact]
    public void Build_LargeRemoteAndTagSets_KeepEveryLeaf()
    {
        var remotes = Enumerable.Range(0, 4275).Select(i => $"origin/users/user{i % 300}/topic{i}").ToList();
        var tags = Enumerable.Range(0, 4781).Select(i => $"release/{i / 50}/v{i}").ToList();

        var remoteRows = Build(remotes, RefTreeSection.Remotes, saved: _ => true);
        var tagRows = Build(tags, RefTreeSection.Tags, saved: _ => true);

        Assert.Equal(4275, remoteRows.Count(r => r.Kind == RefTreeRowKind.Leaf));
        Assert.Equal(4781, tagRows.Count(r => r.Kind == RefTreeRowKind.Leaf));
    }
}
