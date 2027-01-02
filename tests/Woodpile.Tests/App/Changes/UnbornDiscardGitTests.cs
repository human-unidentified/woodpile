using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class UnbornDiscardGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-unborn-discard-").FullName;
    private RepoTabViewModel _tab = null!;

    public void Dispose()
    {
        _tab?.Dispose();
        _repo.Dispose();
        TestDirectory.Delete(_folder);
    }

    [Fact]
    public async Task DiscardAll_WithoutCommits_IsOffAndSaysWhy()
    {
        _repo.WriteFile("new.txt", "new");
        var ui = new InlineUiDispatcher();
        var main = new MainWindowViewModel(
            new SettingsStore(Path.Combine(_folder, "settings.json")),
            fileLog: null,
            new FakeBin(),
            ui,
            new FakeDialogs(),
            cacheDirectory: Path.Combine(_folder, "cache"),
            toHexColor: ColorText.ToHex);
        main.LoadPreferences();
        _tab = await TestTab.OpenAsync(_repo, ui);
        main.Tabs.Add(_tab);
        main.ActiveTab = _tab;
        _tab.SetRefreshMode(RefreshMode.Paused);
        await _tab.RefreshStatusAsync(TestContext.Current.CancellationToken);

        Assert.False(main.CanDiscard);
        Assert.Equal(DisabledActionRules.DiscardAllWithoutCommitsReason, main.DiscardToolTip);

        // The button still discards the selected files.
        var changed = new List<string?>();
        main.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        _tab.IsChangesView = true;
        _tab.SelectedChange = _tab.UnstagedChanges[0];

        Assert.True(main.CanDiscard);
        Assert.Equal("Discard changes", main.DiscardToolTip);
        Assert.Contains(nameof(MainWindowViewModel.CanDiscard), changed);
    }
}
