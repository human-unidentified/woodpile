using Woodpile.Platform.Storage;

namespace Woodpile.Tests.Platform;

public sealed class RepositorySettingsTests
{
    [Fact]
    public void IsEmpty_forDefaultEntry_isTrue()
    {
        Assert.True(new Settings.RepositorySettings().IsEmpty);
    }

    [Fact]
    public void IsEmpty_whenRecentCommitMessagesIsNull_isTrueAndDoesNotThrow()
    {
        var repository = new Settings.RepositorySettings { RecentCommitMessages = null! };

        Assert.True(repository.IsEmpty);
    }

    public static TheoryData<Settings.RepositorySettings> EntriesWithData => new()
    {
        new Settings.RepositorySettings { DisplayName = "Name" },
        new Settings.RepositorySettings { BaseBranch = "main" },
        new Settings.RepositorySettings { PullBehavior = "rebase" },
        new Settings.RepositorySettings { IgnoreDirtySubmodules = true },
        new Settings.RepositorySettings { HealthSuggestionDismissed = true },
        new Settings.RepositorySettings { HistoryGraphWidth = 120 },
        new Settings.RepositorySettings { RecentCommitMessages = ["fix: one"] },
        System.Text.Json.JsonSerializer.Deserialize<Settings.RepositorySettings>("{\"future\":1}")!,
        new Settings.RepositorySettings { SidebarFolders = new() { Expanded = ["tags/release"] } },
        new Settings.RepositorySettings { SidebarFolders = new() { Collapsed = ["heads/feature"] } },
        System.Text.Json.JsonSerializer.Deserialize<Settings.RepositorySettings>("{\"SidebarFolders\":{\"future\":1}}")!,
    };

    [Fact]
    public void IsEmpty_WithCommitDraft_IsFalse()
    {
        var withDraft = new Settings.RepositorySettings { CommitDrafts = { [@"C:\repo"] = "draft" } };

        Assert.False(withDraft.IsEmpty);
        Assert.True(new Settings.RepositorySettings { CommitDrafts = new() }.IsEmpty);
    }

    [Fact]
    public void IsEmpty_WithEmptyOrNullSidebarFolders_IsTrue()
    {
        Assert.True(new Settings.RepositorySettings { SidebarFolders = new() { Expanded = [], Collapsed = [] } }.IsEmpty);
        Assert.True(new Settings.RepositorySettings { SidebarFolders = null! }.IsEmpty);
    }

    [Theory]
    [MemberData(nameof(EntriesWithData))]
    public void IsEmpty_whenTheEntryHasUserData_isFalse(Settings.RepositorySettings repository)
    {
        Assert.False(repository.IsEmpty);
    }
}
