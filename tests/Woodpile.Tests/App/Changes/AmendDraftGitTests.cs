using System.Diagnostics.CodeAnalysis;
using Woodpile.App.ViewModels;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
[SuppressMessage("Design", "CA1001", Justification = "xUnit calls IAsyncLifetime.DisposeAsync, which disposes the repository.")]
public sealed class AmendDraftGitTests : IAsyncLifetime
{
    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-amend-").FullName;
    private readonly InlineUiDispatcher _ui = new();
    private MainWindowViewModel _viewModel = null!;

    public async ValueTask InitializeAsync()
    {
        SharedStart.CopyTo(_repo, nameof(AmendDraftGitTests), repo =>
        {
            repo.WriteFile("file.txt", "one\n");
            repo.Run("add", ".");
            repo.Run("commit", "--quiet", "-m", "First");
        });
        var store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        _viewModel = TestMainViewModel.Create(store, _ui, new FakeDialogs());
        await Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        foreach (var tab in _viewModel.Tabs.ToList())
        {
            _viewModel.CloseTab(tab);
        }

        _repo.Dispose();
        TestDirectory.Delete(_folder);
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task CloseTab_WithAmendOn_KeepsTheTextForAmendOnly()
    {
        var tab = await OpenAsync();
        await SetAmendAsync(tab, true);
        tab.CommitMessage = "First, reworded";

        tab = await ReopenAsync(tab);

        Assert.False(tab.Amend);
        Assert.Equal(string.Empty, tab.CommitMessage);
        await SetAmendAsync(tab, true);
        Assert.Equal("First, reworded", tab.CommitMessage);
    }

    [Fact]
    public async Task AmendDraft_BesideACommitDraft_IsShownOnlyWhileAmendIsOn()
    {
        var tab = await OpenAsync();
        tab.CommitMessage = "Next commit";
        await SetAmendAsync(tab, true);
        tab.CommitMessage = "First, reworded";
        tab = await ReopenAsync(tab);
        Assert.Equal("Next commit", tab.CommitMessage);

        await SetAmendAsync(tab, true);
        Assert.Equal("First, reworded", tab.CommitMessage);

        await SetAmendAsync(tab, false);
        Assert.Equal("Next commit", tab.CommitMessage);

        await SetAmendAsync(tab, true);
        await CommitAsync(tab);
        Assert.Equal("Next commit", tab.CommitMessage);
    }

    [Fact]
    public async Task Amend_ThatIsNotEdited_SavesNoDraft()
    {
        var tab = await OpenAsync();
        await SetAmendAsync(tab, true);
        Assert.Equal("First", tab.CommitMessage);

        tab = await ReopenAsync(tab);
        _repo.Run("commit", "--quiet", "--amend", "-m", "Changed outside");

        await SetAmendAsync(tab, true);
        Assert.Equal("Changed outside", tab.CommitMessage);
    }

    [Fact]
    public async Task Commit_WithoutAmend_MovesTheAmendDraftToTheRecentMessages()
    {
        var tab = await OpenAsync();
        await SetAmendAsync(tab, true);
        tab.CommitMessage = "First, reworded";
        await SetAmendAsync(tab, false);
        tab.CommitMessage = "Second";
        _repo.WriteFile("file.txt", "two\n");
        _repo.Run("add", ".");
        await CommitAsync(tab);

        await SetAmendAsync(tab, true);

        Assert.Equal("Second", tab.CommitMessage);
        Assert.Contains("First, reworded", RecentMessages(tab));
    }

    [Fact]
    public async Task AmendOn_AfterALaterEdit_KeepsTheNewerText()
    {
        var tab = await OpenAsync();
        await SetAmendAsync(tab, true);
        tab.CommitMessage = "Fix foo";
        await SetAmendAsync(tab, false);
        tab.CommitMessage = "Fix foo and bar";

        await SetAmendAsync(tab, true);

        Assert.Equal("Fix foo and bar", tab.CommitMessage);
        Assert.Contains("Fix foo", RecentMessages(tab));
    }

    [Fact]
    public async Task AmendOn_AfterHeadMoved_ShowsTheHeadMessageAndKeepsTheDraftAsRecent()
    {
        var tab = await OpenAsync();
        await SetAmendAsync(tab, true);
        tab.CommitMessage = "First, reworded";
        tab = await ReopenAsync(tab);
        _repo.Run("commit", "--quiet", "--allow-empty", "-m", "Made in a terminal");

        await SetAmendAsync(tab, true);

        Assert.Equal("Made in a terminal", tab.CommitMessage);
        Assert.Contains("First, reworded", RecentMessages(tab));
    }

    [Fact]
    public async Task AmendOff_AfterTheDraftWasShownInAnEmptyBox_EmptiesTheBox()
    {
        var tab = await OpenAsync();
        await SetAmendAsync(tab, true);
        tab.CommitMessage = "First, reworded";
        tab = await ReopenAsync(tab);
        await SetAmendAsync(tab, true);

        await SetAmendAsync(tab, false);

        Assert.Equal(string.Empty, tab.CommitMessage);
    }

    [Fact]
    public async Task RefusedAmend_AfterHeadMoved_KeepsTheShownDraft_AndAmendOffRestoresTheBox()
    {
        var tab = await RefuseAmendOfTheShownDraftAsync();

        await SetAmendAsync(tab, false);

        Assert.Equal("Next commit", tab.CommitMessage);
        await SetAmendAsync(tab, true);
        Assert.Equal("First, reworded", tab.CommitMessage);
    }

    [Fact]
    public async Task RefusedAmend_AfterHeadMoved_KeepsTheShownDraft_WhenTheTabCloses()
    {
        var tab = await RefuseAmendOfTheShownDraftAsync();

        tab = await ReopenAsync(tab);
        await SetAmendAsync(tab, true);

        Assert.Equal("First, reworded", tab.CommitMessage);
    }

    private async Task<RepoTabViewModel> RefuseAmendOfTheShownDraftAsync()
    {
        var tab = await OpenAsync();
        tab.CommitMessage = "Next commit";
        await SetAmendAsync(tab, true);
        tab.CommitMessage = "First, reworded";
        tab = await ReopenAsync(tab);
        await SetAmendAsync(tab, true);
        SaveDrafts();
        _repo.Run("commit", "--quiet", "--allow-empty", "-m", "Made in a terminal");

        await tab.RefreshStatusAsync();
        var refusal = await tab.CommitAsync();

        await _ui.WaitForObservedAsync();
        Assert.NotNull(refusal);
        Assert.Equal("First, reworded", tab.CommitMessage);
        return tab;
    }

    // The user waits long enough for the draft timer.
    private void SaveDrafts()
    {
        foreach (var timer in _ui.Timers.Where(timer => timer.IsEnabled && timer.Interval == TimeSpan.FromSeconds(2)).ToList())
        {
            timer.Tick();
        }
    }

    private List<string> RecentMessages(RepoTabViewModel tab) =>
        _viewModel.GetRepositorySettings(tab.RepoPath).RecentCommitMessages;

    private async Task<RepoTabViewModel> OpenAsync()
    {
        await _viewModel.OpenRepositoryAsync(_repo.RepoPath);
        await _ui.WaitForObservedAsync();
        return Assert.Single(_viewModel.Tabs);
    }

    private async Task<RepoTabViewModel> ReopenAsync(RepoTabViewModel tab)
    {
        _viewModel.CloseTab(tab);
        await _ui.WaitForObservedAsync();
        return await OpenAsync();
    }

    private async Task SetAmendAsync(RepoTabViewModel tab, bool amend)
    {
        tab.Amend = amend;
        await _ui.WaitForObservedAsync();
    }

    private async Task CommitAsync(RepoTabViewModel tab)
    {
        await tab.RefreshStatusAsync();
        await tab.CommitAsync();
        await _ui.WaitForObservedAsync();
    }
}
