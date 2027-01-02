using System.Collections.Specialized;
using System.Runtime.CompilerServices;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Git.Ops;
using Woodpile.Platform.Shell;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class MainWindowViewModelTabsGitTests : IDisposable
{
    private readonly List<TempRepo> _repos = [new(), new(), new()];
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-tabs-").FullName;
    private readonly InlineUiDispatcher _ui = new();

    public void Dispose()
    {
        _repos.ForEach(repo => repo.Dispose());
        TestDirectory.Delete(_folder);
    }

    [Fact]
    public async Task StartAfterAStartWithoutTabs_SelectsTheLastActiveTab()
    {
        var store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        store.Save(new Settings
        {
            OpenRepositories = [.. _repos.Select(repo => repo.RepoPath)],
            ActiveRepository = _repos[1].RepoPath,
        });

        await CreateViewModel(opensWithoutTabs: true).InitializeAsync();
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        await _ui.WaitForObservedAsync();

        Assert.Same(viewModel.Tabs[1], viewModel.ActiveTab);
        foreach (var tab in viewModel.Tabs.ToList())
        {
            viewModel.CloseTab(tab);
        }

        await _ui.WaitForObservedAsync();
    }

    [Fact]
    public async Task CloseTab_OfTheActiveTab_SelectsItsNeighbor()
    {
        var viewModel = CreateViewModel();
        viewModel.LoadPreferences();
        foreach (var repo in _repos)
        {
            await viewModel.OpenRepositoryAsync(repo.RepoPath);
            await _ui.WaitForObservedAsync();
        }

        var tabs = viewModel.Tabs.ToList();
        Assert.Equal(3, tabs.Count);

        viewModel.ActiveTab = tabs[1];
        viewModel.CloseTab(tabs[1]);
        Assert.Equal([tabs[0], tabs[2]], viewModel.Tabs);
        Assert.Same(tabs[0], viewModel.ActiveTab);

        viewModel.CloseTab(tabs[0]);
        Assert.Same(tabs[2], viewModel.ActiveTab);

        viewModel.CloseTab(tabs[2]);
        Assert.Null(viewModel.ActiveTab);
        await _ui.WaitForObservedAsync();
    }

    [Fact]
    public async Task Restore_DropsADeletedFolderWithoutAnError()
    {
        var gone = Path.Combine(_folder, "removed-worktree");
        var store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        store.Save(new Settings
        {
            OpenRepositories = [gone, _repos[0].RepoPath],
            ActiveRepository = gone,
        });

        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        await _ui.WaitForObservedAsync();

        var tab = Assert.Single(viewModel.Tabs);
        Assert.Same(tab, viewModel.ActiveTab);
        Assert.Empty(viewModel.FailedRepositories);
        Assert.Equal(string.Empty, viewModel.StatusMessage);
        var saved = store.Load();
        Assert.Equal([tab.RepoPath], saved.OpenRepositories);
        Assert.Equal(tab.RepoPath, saved.ActiveRepository);
        viewModel.CloseTab(tab);
        await _ui.WaitForObservedAsync();
    }

    [Fact]
    public async Task MoveTab_SavesTheNewOrder()
    {
        var viewModel = await OpenAllAsync();
        var tabs = viewModel.Tabs.ToList();
        viewModel.ActiveTab = tabs[1];

        viewModel.MoveTab(tabs[2], 0);

        var saved = new SettingsStore(Path.Combine(_folder, "settings.json")).Load();
        Assert.Equal([tabs[2].RepoPath, tabs[0].RepoPath, tabs[1].RepoPath], saved.OpenRepositories);
        Assert.Equal(tabs[1].RepoPath, saved.ActiveRepository);
        await CloseAllAsync(viewModel);
    }

    [Fact]
    public async Task MoveTab_OfTheActiveTab_NeverMovesTheActiveItem()
    {
        var viewModel = await OpenAllAsync();
        var tabs = viewModel.Tabs.ToList();
        viewModel.ActiveTab = tabs[0];
        var movedActive = false;
        viewModel.Tabs.CollectionChanged += (_, e) =>
            movedActive |= e.Action == NotifyCollectionChangedAction.Move && ReferenceEquals(e.OldItems![0], tabs[0]);

        viewModel.MoveTab(tabs[0], 2);
        Assert.Equal([tabs[1], tabs[2], tabs[0]], viewModel.Tabs);

        viewModel.MoveTab(tabs[0], 0);
        Assert.Equal(tabs, viewModel.Tabs);
        Assert.False(movedActive);
        await CloseAllAsync(viewModel);
    }

    [Fact]
    public async Task MoveTab_OutOfRangeOrClosedTab_IsSafe()
    {
        var viewModel = await OpenAllAsync();
        var tabs = viewModel.Tabs.ToList();

        viewModel.MoveTab(tabs[1], -1);
        Assert.Equal([tabs[1], tabs[0], tabs[2]], viewModel.Tabs);
        viewModel.MoveTab(tabs[1], 100);
        Assert.Equal([tabs[0], tabs[2], tabs[1]], viewModel.Tabs);

        viewModel.CloseTab(tabs[1]);
        viewModel.MoveTab(tabs[1], 0);
        Assert.Equal([tabs[0], tabs[2]], viewModel.Tabs);
        await CloseAllAsync(viewModel);
    }

    [Fact]
    public async Task Restore_KeepsAWorktreeTabAwayFromItsRepository()
    {
        var worktree = Path.Combine(_folder, "worktree");
        _repos[0].WriteFile("a.txt", "one");
        _repos[0].Commit("First");
        _repos[0].Run("worktree", "add", "--quiet", "-b", "topic", worktree);
        var store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        store.Save(new Settings { OpenRepositories = [_repos[0].RepoPath, _repos[1].RepoPath, worktree] });

        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        await _ui.WaitForObservedAsync();

        Assert.Equal(
            new[] { _repos[0].RepoPath, _repos[1].RepoPath, worktree }.Select(Path.GetFullPath),
            store.Load().OpenRepositories.Select(Path.GetFullPath));
        await CloseAllAsync(viewModel);
    }

    [Fact]
    public async Task OpenWorktreeTab_StillOpensNextToItsRepository()
    {
        var worktree = Path.Combine(_folder, "worktree");
        _repos[0].WriteFile("a.txt", "one");
        _repos[0].Commit("First");
        _repos[0].Run("worktree", "add", "--quiet", "-b", "topic", worktree);
        var viewModel = CreateViewModel();
        viewModel.LoadPreferences();
        await viewModel.OpenRepositoryAsync(_repos[0].RepoPath);
        await viewModel.OpenRepositoryAsync(_repos[1].RepoPath);

        await viewModel.OpenWorktreeTabAsync(worktree);
        await _ui.WaitForObservedAsync();

        Assert.Same(viewModel.ActiveTab, viewModel.Tabs[1]);
        await CloseAllAsync(viewModel);
    }

    private async Task<MainWindowViewModel> OpenAllAsync()
    {
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        foreach (var repo in _repos)
        {
            await viewModel.OpenRepositoryAsync(repo.RepoPath);
            await _ui.WaitForObservedAsync();
        }

        return viewModel;
    }

    private async Task CloseAllAsync(MainWindowViewModel viewModel)
    {
        foreach (var tab in viewModel.Tabs.ToList())
        {
            viewModel.CloseTab(tab);
        }

        await _ui.WaitForObservedAsync();
    }

    [Fact]
    public async Task Restore_RepositoryEntrySetToNull_OpensAllTabs()
    {
        var store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        store.Save(new Settings
        {
            OpenRepositories = [_repos[0].RepoPath, _repos[1].RepoPath],
            Repositories =
            {
                [_repos[0].RepoPath] = null!,
                [_repos[1].RepoPath] = new Settings.RepositorySettings { BaseBranch = "develop" },
            },
        });

        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        await _ui.WaitForObservedAsync();

        Assert.Equal([_repos[0].RepoPath, _repos[1].RepoPath], viewModel.Tabs.Select(tab => tab.RepoPath));
        Assert.Equal([_repos[0].RepoPath, _repos[1].RepoPath], store.Load().OpenRepositories);
        foreach (var tab in viewModel.Tabs.ToList())
        {
            viewModel.CloseTab(tab);
        }

        await _ui.WaitForObservedAsync();
    }

    [Fact]
    public async Task Restore_KeepsAFolderOnADriveThatIsNotConnected()
    {
        // Elsewhere the root is always there, so a missing parent folder stands for the volume.
        var offline = Path.Combine(_folder, "not-mounted", "repo");
        if (OperatingSystem.IsWindows())
        {
            var used = DriveInfo.GetDrives().Select(drive => char.ToUpperInvariant(drive.Name[0])).ToHashSet();
            var letter = "ZYXWVUTSRQ".First(candidate => !used.Contains(candidate));
            offline = $@"{letter}:\repos\offline";
        }

        var store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        store.Save(new Settings { OpenRepositories = [offline], ActiveRepository = offline });

        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();

        Assert.Equal(offline, Assert.Single(viewModel.FailedRepositories).Path);
        var saved = store.Load();
        Assert.Equal([offline], saved.OpenRepositories);
        Assert.Equal(offline, saved.ActiveRepository);
    }

    [Fact]
    public async Task Restore_WaitsForASlowDiskOffTheCaller_AndLosesNoTab()
    {
        var slow = Path.Combine(_folder, "slow");
        var store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        store.Save(new Settings { OpenRepositories = [_repos[0].RepoPath, slow, _repos[1].RepoPath] });
        using var release = new ManualResetEventSlim();
        var isReleasedByTheTest = false;
        var viewModel = CreateViewModel(readAttributes: path =>
        {
            if (path == slow)
            {
                isReleasedByTheTest = release.Wait(TimeSpan.FromSeconds(10));
                throw new IOException("The network path was not found.");
            }

            return File.GetAttributes(path);
        });

        var restore = viewModel.InitializeAsync();
        Assert.False(restore.IsCompleted);
        while (viewModel.Tabs.Count == 0)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        viewModel.CloseTab(viewModel.Tabs[0]);
        viewModel.PersistPreferences();
        Assert.Equal([_repos[0].RepoPath, slow, _repos[1].RepoPath], store.Load().OpenRepositories);
        release.Set();
        await restore;
        await _ui.WaitForObservedAsync();

        Assert.True(isReleasedByTheTest);
        var tab = Assert.Single(viewModel.Tabs);
        Assert.Equal([tab.RepoPath, slow], store.Load().OpenRepositories);
        viewModel.CloseTab(tab);
        await _ui.WaitForObservedAsync();
    }

    [Fact]
    public async Task Restore_DoesNotBlockTheCallerWhileItLooksAtTheDisk()
    {
        var store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        store.Save(new Settings { OpenRepositories = [Path.Combine(_folder, "slow")] });
        using var release = new ManualResetEventSlim();
        var isReleasedByTheTest = false;
        var viewModel = CreateViewModel(readAttributes: _ =>
        {
            isReleasedByTheTest = release.Wait(TimeSpan.FromSeconds(10));
            throw new IOException("The network path was not found.");
        });

        var restore = viewModel.InitializeAsync();
        release.Set();
        await restore;

        Assert.True(isReleasedByTheTest);
    }

    [Fact]
    public async Task OpenWithoutTabs_DoesNotLookAtTheDisk()
    {
        var store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        var missing = Path.Combine(_folder, "missing");
        store.Save(new Settings { OpenRepositories = [missing] });
        var reads = 0;

        var viewModel = CreateViewModel(opensWithoutTabs: true, readAttributes: path =>
        {
            reads++;
            return File.GetAttributes(path);
        });
        await viewModel.InitializeAsync();

        Assert.Equal(0, reads);
        Assert.Equal(missing, Assert.Single(viewModel.FailedRepositories).Path);
    }

    [Fact]
    public async Task OpenRepository_OfAMissingFolder_ShowsAnError()
    {
        var viewModel = CreateViewModel();
        viewModel.LoadPreferences();

        await viewModel.OpenRepositoryAsync(Path.Combine(_folder, "missing"));

        Assert.Empty(viewModel.Tabs);
        Assert.NotEqual(string.Empty, viewModel.StatusMessage);
    }

    [Fact]
    public async Task OpenRepository_WithATrailingSeparator_ActivatesTheExistingTab()
    {
        var viewModel = CreateViewModel();
        viewModel.LoadPreferences();
        await viewModel.OpenRepositoryAsync(_repos[0].RepoPath);
        await _ui.WaitForObservedAsync();
        var tab = Assert.Single(viewModel.Tabs);

        await viewModel.OpenRepositoryAsync(_repos[0].RepoPath + Path.DirectorySeparatorChar);
        await _ui.WaitForObservedAsync();

        Assert.Same(tab, Assert.Single(viewModel.Tabs));
        Assert.Same(tab, viewModel.ActiveTab);
        await CloseAllTabsAsync(viewModel);
    }

    [Fact]
    public async Task StartupFolder_SubfolderOfAnOpenRepository_ActivatesItsTab()
    {
        var store = SaveSessionWithTwoRepositories();
        var subfolder = Path.Combine(_repos[0].RepoPath, "sub");
        Directory.CreateDirectory(subfolder);
        var viewModel = CreateViewModel(startupFolder: subfolder);

        await viewModel.InitializeAsync();
        await _ui.WaitForObservedAsync();

        Assert.Equal(2, viewModel.Tabs.Count);
        Assert.Equal(_repos[0].RepoPath, viewModel.ActiveTab?.RepoPath);
        Assert.Equal([_repos[0].RepoPath, _repos[1].RepoPath], store.Load().OpenRepositories);
        await CloseAllTabsAsync(viewModel);
    }

    [Fact]
    public async Task StartupFolder_NewRepository_OpensAsTheThirdTabAndSavesAllTabs()
    {
        var store = SaveSessionWithTwoRepositories();
        var viewModel = CreateViewModel(startupFolder: _repos[2].RepoPath);

        await viewModel.InitializeAsync();
        await _ui.WaitForObservedAsync();

        Assert.Equal(3, viewModel.Tabs.Count);
        Assert.Equal(_repos[2].RepoPath, viewModel.ActiveTab?.RepoPath);
        var saved = store.Load();
        Assert.Equal(
            [_repos[0].RepoPath, _repos[1].RepoPath, _repos[2].RepoPath],
            saved.OpenRepositories);
        Assert.Equal(_repos[2].RepoPath, saved.ActiveRepository);
        await CloseAllTabsAsync(viewModel);
    }

    [Fact]
    public async Task StartupFolder_MissingFolder_KeepsTheSessionTabsAndShowsAnError()
    {
        SaveSessionWithTwoRepositories();
        var viewModel = CreateViewModel(startupFolder: Path.Combine(_folder, "missing"));

        await viewModel.InitializeAsync();
        await _ui.WaitForObservedAsync();

        Assert.Equal(
            [_repos[0].RepoPath, _repos[1].RepoPath],
            viewModel.Tabs.Select(tab => tab.RepoPath));
        Assert.NotEqual(string.Empty, viewModel.StatusMessage);
        await CloseAllTabsAsync(viewModel);
    }

    private SettingsStore SaveSessionWithTwoRepositories()
    {
        var store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        store.Save(new Settings
        {
            OpenRepositories = [_repos[0].RepoPath, _repos[1].RepoPath],
            ActiveRepository = _repos[1].RepoPath,
        });
        return store;
    }

    [Fact]
    public async Task LeaveTab_WhileItsLoadingTextShows_RemovesIt()
    {
        var (viewModel, first, second) = await OpenTwoTabsAsync();
        viewModel.StatusMessage = "Stash kept";
        RaiseSearchStatus(first, "Loading the file list...");
        Assert.Equal("Loading the file list...", viewModel.StatusMessage);

        viewModel.ActiveTab = second;

        Assert.Equal(string.Empty, viewModel.StatusMessage);
        await CloseAllTabsAsync(viewModel);
    }

    [Fact]
    public async Task LeaveTab_ClearsTheMessageOfTheLeftTab()
    {
        var (viewModel, first, second) = await OpenTwoTabsAsync();
        viewModel.StatusMessage = "Restored branch feature/a.";

        viewModel.ActiveTab = second;
        Assert.Equal(string.Empty, viewModel.StatusMessage);

        viewModel.ActiveTab = first;
        Assert.Equal(string.Empty, viewModel.StatusMessage);
        await CloseAllTabsAsync(viewModel);
    }

    [Fact]
    public async Task LeaveTab_WhileWoodpileWaitsToClose_KeepsThatMessage()
    {
        var (viewModel, _, second) = await OpenTwoTabsAsync();
        viewModel.StatusMessage = ProgressStopText.WaitingForClose;

        viewModel.ActiveTab = second;

        Assert.Equal(ProgressStopText.WaitingForClose, viewModel.StatusMessage);
        await CloseAllTabsAsync(viewModel);
    }

    [Fact]
    public async Task LeaveTab_ForATabWithAKeptRefreshError_ShowsTheRefreshError()
    {
        var (viewModel, first, second) = await OpenTwoTabsAsync();
        viewModel.StatusMessage = "Stash kept";
        RaiseSearchStatus(first, "Loading the file list...");
        Assert.Equal("Loading the file list...", viewModel.StatusMessage);
        RefreshRetryOf(second).After(RepoChangeKind.Status, RepoChangeKind.Status);
        second.KeepRefreshError("Could not refresh all parts of the view. Press F5.");

        viewModel.ActiveTab = second;

        Assert.Equal("Could not refresh all parts of the view. Press F5.", viewModel.StatusMessage);
        await CloseAllTabsAsync(viewModel);
    }

    [Fact]
    public async Task CloseActiveTab_WhileItsLoadingTextShows_RemovesIt()
    {
        var (viewModel, first, second) = await OpenTwoTabsAsync();
        viewModel.StatusMessage = "Stash kept";
        RaiseSearchStatus(first, "Loading the file list...");
        Assert.Equal("Loading the file list...", viewModel.StatusMessage);

        viewModel.CloseTab(first);

        Assert.Same(second, viewModel.ActiveTab);
        Assert.Equal(string.Empty, viewModel.StatusMessage);
        await CloseAllTabsAsync(viewModel);
    }

    [Fact]
    public async Task ReturnToTab_WhileItsWorkStillRuns_ShowsOnlyTheNextProgressText()
    {
        var (viewModel, first, second) = await OpenTwoTabsAsync();
        viewModel.StatusMessage = "Stash kept";
        RaiseSearchStatus(first, "Loading the file list...");
        Assert.Equal("Loading the file list...", viewModel.StatusMessage);

        viewModel.ActiveTab = second;
        viewModel.ActiveTab = first;
        Assert.Equal(string.Empty, viewModel.StatusMessage);

        RaiseSearchStatus(first, "Building the file list: 40%");
        Assert.Equal("Building the file list: 40%", viewModel.StatusMessage);

        RaiseSearchStatus(first, null);
        Assert.Equal(string.Empty, viewModel.StatusMessage);
        await CloseAllTabsAsync(viewModel);
    }

    [Fact]
    public async Task TabThatEndsItsWorkWhileAnotherTabIsActive_ChangesNothing()
    {
        var (viewModel, first, second) = await OpenTwoTabsAsync();
        viewModel.StatusMessage = "Stash kept";
        RaiseSearchStatus(first, "Loading the file list...");
        viewModel.ActiveTab = second;
        viewModel.StatusMessage = "Refreshed";

        RaiseSearchStatus(first, "Building the file list: 40%");
        RaiseSearchStatus(first, null);

        Assert.Equal("Refreshed", viewModel.StatusMessage);
        await CloseAllTabsAsync(viewModel);
    }

    [Fact]
    public async Task CloseTab_DropsItsKeptStatusMessage_AndALateKeepIsIgnored()
    {
        var (viewModel, first, second) = await OpenTwoTabsAsync();
        viewModel.ActiveTab = second;
        viewModel.KeepStatusMessage(first, "Could not save the labels of linked. Access denied.");
        Assert.True(KeptStatusMessagesOf(viewModel).ContainsKey(first));

        viewModel.CloseTab(first);

        Assert.False(KeptStatusMessagesOf(viewModel).ContainsKey(first));
        viewModel.KeepStatusMessage(first, "A late message for a closed tab.");
        Assert.False(KeptStatusMessagesOf(viewModel).ContainsKey(first));
        await CloseAllTabsAsync(viewModel);
    }

    private async Task<(MainWindowViewModel ViewModel, RepoTabViewModel First, RepoTabViewModel Second)> OpenTwoTabsAsync()
    {
        var viewModel = CreateViewModel();
        viewModel.LoadPreferences();
        foreach (var repo in _repos.Take(2))
        {
            await viewModel.OpenRepositoryAsync(repo.RepoPath);
            await _ui.WaitForObservedAsync();
        }

        var tabs = viewModel.Tabs.ToList();
        Assert.Equal(2, tabs.Count);
        viewModel.ActiveTab = tabs[0];
        await _ui.WaitForObservedAsync();
        return (viewModel, tabs[0], tabs[1]);
    }

    private async Task CloseAllTabsAsync(MainWindowViewModel viewModel)
    {
        foreach (var tab in viewModel.Tabs.ToList())
        {
            viewModel.CloseTab(tab);
        }

        await _ui.WaitForObservedAsync();
    }

    private static void RaiseSearchStatus(RepoTabViewModel tab, string? text)
    {
        var handler = SearchStatusChangedOf(tab);
        handler?.Invoke(text);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "SearchStatusChanged")]
    private static extern ref Action<string?>? SearchStatusChangedOf(RepoTabViewModel tab);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_refreshRetry")]
    private static extern ref RefreshRetry RefreshRetryOf(RepoTabViewModel tab);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_keptStatusMessages")]
    private static extern ref Dictionary<RepoTabViewModel, string> KeptStatusMessagesOf(MainWindowViewModel viewModel);

    private MainWindowViewModel CreateViewModel(
        bool opensWithoutTabs = false,
        Func<string, FileAttributes>? readAttributes = null,
        string? startupFolder = null) =>
        new(
            new SettingsStore(Path.Combine(_folder, "settings.json")),
            null,
            new PlatformShell(),
            _ui,
            new FakeDialogs(),
            Path.Combine(_folder, "cache"),
            ColorText.ToHex)
        {
            OpensWithoutTabs = opensWithoutTabs,
            StartupFolder = startupFolder,
            ReadAttributes = readAttributes ?? File.GetAttributes,
        };
}
