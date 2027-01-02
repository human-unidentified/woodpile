using System.Diagnostics.CodeAnalysis;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;
using Woodpile.Tests.Git.Ops;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
[SuppressMessage("Design", "CA1001", Justification = "xUnit calls IAsyncLifetime.DisposeAsync, which disposes the repository.")]
public sealed class BranchFlowGitTests : IAsyncLifetime
{
    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-branch-").FullName;
    private readonly string _remote = RemoteTestHelpers.CreateBareRemote();
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();
    private SettingsStore _store = null!;
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;

    public async ValueTask InitializeAsync()
    {
        _repo.WriteFile("a.txt", "first");
        _repo.Commit("Add a file");
        _repo.Run("branch", "topic");
        _repo.Run("remote", "add", "origin", _remote);
        _repo.Run("push", "--quiet", "-u", "origin", "main");
        _repo.Run("push", "--quiet", "origin", "topic");
        _repo.Run("branch", "-D", "topic");
        _store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        _main = TestMainViewModel.Create(_store, _ui, _dialogs);
        _main.PersistPreferences();
        _tab = await TestTab.OpenAsync(_repo, _ui);
        _main.Tabs.Add(_tab);
        _main.ActiveTab = _tab;
        // Becoming the active tab turns the watcher on again; these tests drive refreshes themselves.
        _tab.SetRefreshMode(RefreshMode.Paused);
    }

    public ValueTask DisposeAsync()
    {
        _tab.Dispose();
        _repo.Dispose();
        RemoteTestHelpers.DeleteDirectory(_remote);
        TestDirectory.Delete(_folder);
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task CheckoutRemote_OfABranchInAnotherWorktree_OpensThatWorktree()
    {
        var linked = _repo.RepoPath + "-linked";
        _repo.Run("worktree", "add", "--quiet", linked, "-b", "topic");
        try
        {
            await _tab.LoadHistoryAsync();
            _dialogs.Answer(new CheckoutRemoteDialogResult("topic", Track: false, CheckoutExisting: true));

            await _main.Branches.CheckoutRemoteAsync(_tab, "origin/topic");

            Assert.Equal(Path.GetFileName(linked), Path.GetFileName(_main.ActiveTab!.RepoPath));
            Assert.Equal("main", _repo.Run("branch", "--show-current").StandardOutput.Trim());
        }
        finally
        {
            _main.ActiveTab?.Dispose();
            TestDirectory.Delete(linked);
        }
    }

    [Fact]
    public async Task CancelledCreate_AddsNothingAndSavesNothing()
    {
        var settings = File.ReadAllText(_store.SettingsPath);
        _dialogs.Answer(null);

        await _main.Branches.CreateAsync(_tab);

        var request = Assert.IsType<BranchDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(["main"], request.ExistingBranchNames);
        Assert.Null(request.StartBranch);
        Assert.NotNull(request.ValidateName);
        Assert.True(await request.ValidateName!("feature/demo", CancellationToken.None));
        Assert.False(await request.ValidateName!("bad..name", CancellationToken.None));
        Assert.Equal("main", CurrentBranch());
        Assert.Equal(string.Empty, Branch("feature/demo"));
        Assert.Equal(string.Empty, _tab.Progress.Title);
        Assert.Equal(settings, File.ReadAllText(_store.SettingsPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConfirmedCreate_MakesTheBranchWithTheChosenOptions(bool checkout)
    {
        _repo.Run("branch", "base");
        _repo.WriteFile("b.txt", "second");
        _repo.Commit("Second commit");
        _dialogs.Answer(new BranchDialogResult("feature/demo", checkout, UseSelectedCommit: false));

        await _main.Branches.CreateAsync(_tab, "base", "From base");

        var request = Assert.IsType<BranchDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(("base", "From base"), (request.StartBranch, request.StartLabelText));
        Assert.Equal(["base", "main"], request.ExistingBranchNames);
        Assert.Equal(checkout ? "feature/demo" : "main", CurrentBranch());
        Assert.Equal(_repo.Run("rev-parse", "base").StandardOutput.Trim(), _repo.Run("rev-parse", "feature/demo").StandardOutput.Trim());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConfirmedCreate_FromSelectedCommit_UsesThatCommit(bool checkout)
    {
        var first = _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        _repo.WriteFile("b.txt", "second");
        _repo.Commit("Second commit");
        var head = _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        Assert.NotEqual(first, head);
        await _tab.LoadHistoryAsync();
        await _tab.SelectCommitByShaAsync(first);
        Assert.Equal(first, _tab.CommitDetails.SelectedCommit?.Sha);
        var selectedShortSha = _tab.CommitDetails.SelectedCommit!.ShortSha;
        var selectedSubject = _tab.CommitDetails.SelectedCommit!.Subject;
        _dialogs.Answer(new BranchDialogResult("feature/demo", checkout, UseSelectedCommit: true));

        await _main.Branches.CreateAsync(_tab);

        var request = Assert.IsType<BranchDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(selectedShortSha, request.SelectedShortSha);
        Assert.Equal(selectedSubject, request.SelectedSubject);
        Assert.Null(request.StartBranch);
        Assert.Equal(checkout ? "feature/demo" : "main", CurrentBranch());
        Assert.Equal(first, _repo.Run("rev-parse", "feature/demo").StandardOutput.Trim());
        Assert.Equal(checkout ? first : head, _repo.Run("rev-parse", "HEAD").StandardOutput.Trim());
    }

    [Fact]
    public async Task CancelledDelete_KeepsTheBranchAndSavesNothing()
    {
        _repo.Run("branch", "merged");
        var settings = File.ReadAllText(_store.SettingsPath);
        _dialogs.Answer(false);

        await _main.Branches.DeleteAsync(_tab, new BranchItem("merged", IsCurrent: false));

        Assert.Equal(
            new ConfirmRequest("Delete branch", "Delete branch \"merged\"?", null, "Delete branch", Dangerous: true),
            Assert.Single(_dialogs.Shown));
        Assert.Equal("merged", Branch("merged"));
        Assert.Equal(string.Empty, _tab.Progress.Title);
        Assert.Equal(settings, File.ReadAllText(_store.SettingsPath));
    }

    [Fact]
    public async Task ConfirmedDelete_RemovesTheMergedBranch()
    {
        _repo.Run("branch", "merged");
        _dialogs.Answer(true);

        await _main.Branches.DeleteAsync(_tab, new BranchItem("merged", IsCurrent: false));

        Assert.Equal(string.Empty, Branch("merged"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnmergedBranch_AsksForForceDelete(bool confirm)
    {
        _repo.Run("checkout", "--quiet", "-b", "unmerged");
        _repo.WriteFile("b.txt", "unmerged");
        _repo.Commit("Unmerged commit");
        _repo.Checkout("main");
        _dialogs.Answer(confirm);

        await _main.Branches.DeleteAsync(_tab, new BranchItem("unmerged", IsCurrent: false));

        Assert.Equal(
            new ConfirmRequest(
                "Force delete branch",
                "Branch 'unmerged' is not fully merged. Delete it anyway?",
                null,
                "Force delete",
                Dangerous: true),
            Assert.Single(_dialogs.Shown));
        Assert.Equal(confirm ? string.Empty : "unmerged", Branch("unmerged"));
    }

    [Fact]
    public async Task CurrentBranch_IsNotDeletedAndAsksNothing()
    {
        await _main.Branches.DeleteAsync(_tab, new BranchItem("main", IsCurrent: true));

        Assert.Empty(_dialogs.Shown);
        Assert.Equal("main", Branch("main"));
    }

    [Fact]
    public async Task CancelledCheckoutRemote_AddsNothingAndSavesNothing()
    {
        var settings = File.ReadAllText(_store.SettingsPath);
        _dialogs.Answer(null);

        await _main.Branches.CheckoutRemoteAsync(_tab, "origin/topic");

        var request = Assert.IsType<CheckoutRemoteDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(("origin/topic", "topic"), (request.RemoteBranchName, request.InitialLocalBranch));
        Assert.Equal(["main"], request.ExistingLocalBranches);
        Assert.NotNull(request.ValidateName);
        Assert.True(await request.ValidateName!("feature/demo", CancellationToken.None));
        Assert.False(await request.ValidateName!("bad..name", CancellationToken.None));
        Assert.Equal("main", CurrentBranch());
        Assert.Equal(string.Empty, Branch("topic"));
        Assert.Equal(string.Empty, _tab.Progress.Title);
        Assert.Equal(settings, File.ReadAllText(_store.SettingsPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConfirmedCheckoutRemote_CreatesTheLocalBranch(bool track)
    {
        _dialogs.Answer(new CheckoutRemoteDialogResult("topic", track, CheckoutExisting: false));

        await _main.Branches.CheckoutRemoteAsync(_tab, "origin/topic");

        Assert.Equal("topic", CurrentBranch());
        Assert.Equal(track ? "refs/remotes/origin/topic" : string.Empty, Upstream("topic"));
    }

    [Fact]
    public async Task ConfirmedCheckoutRemote_ExistingLocalBranch_SwitchesToIt()
    {
        _repo.Run("branch", "topic");
        _dialogs.Answer(new CheckoutRemoteDialogResult("topic", Track: true, CheckoutExisting: true));

        await _main.Branches.CheckoutRemoteAsync(_tab, "origin/topic");

        var request = Assert.IsType<CheckoutRemoteDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(["main", "topic"], request.ExistingLocalBranches);
        Assert.Equal("topic", CurrentBranch());
        Assert.Equal(string.Empty, Upstream("topic"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeleteRemote_DeletesTheRemoteBranchOnlyWhenConfirmed(bool confirm)
    {
        _dialogs.Answer(confirm);

        await _main.Branches.DeleteRemoteAsync(_tab, SeenRemoteTopic());

        Assert.Equal(
            new ConfirmRequest(
                "Delete remote branch",
                "Delete remote branch \"origin/topic\" from remote \"origin\"?",
                null,
                "Delete remote branch",
                Dangerous: true),
            Assert.Single(_dialogs.Shown));
        Assert.Equal(confirm, RemoteRef("refs/heads/topic").Length == 0);
        Assert.Null(_tab.Progress.Error);
    }

    [Fact]
    public async Task DeleteRemote_AfterSomeoneElsePushed_KeepsTheRemoteBranch()
    {
        var seen = SeenRemoteTopic();
        _repo.WriteFile("b.txt", "second");
        _repo.Commit("Commit of another user");
        // A push to the path leaves the remote-tracking ref as it is.
        _repo.Run("push", "--quiet", _remote, "HEAD:refs/heads/topic");
        var newTip = RemoteRef("refs/heads/topic");
        _dialogs.Answer(true);

        await _main.Branches.DeleteRemoteAsync(_tab, seen);

        Assert.Equal(newTip, RemoteRef("refs/heads/topic"));
        Assert.Equal(
            "The branch 'topic' on origin changed or was already deleted there. Woodpile did not delete it there. Fetch with Prune first, then try again.",
            _tab.Progress.Error);
    }

    [Fact]
    public async Task DeleteRemote_WithoutConfiguredRemote_ShowsTheError()
    {
        _dialogs.Answer(FakeDialogs.Close);

        await _main.Branches.DeleteRemoteAsync(_tab, new SidebarRefItem("topic", "", "gone/topic"));

        Assert.Equal(
            new ShownError("Delete remote branch", "The selected branch has no configured remote."),
            Assert.Single(_dialogs.Shown));
    }

    private SidebarRefItem SeenRemoteTopic() =>
        new("topic", _repo.Run("rev-parse", "refs/remotes/origin/topic").StandardOutput.Trim(), "origin/topic");

    private string RemoteRef(string name) =>
        _repo.Run("-C", _remote, "for-each-ref", "--format=%(objectname)", name).StandardOutput.Trim();

    private string CurrentBranch() => _repo.Run("rev-parse", "--abbrev-ref", "HEAD").StandardOutput.Trim();

    private string Branch(string name) =>
        _repo.Run("for-each-ref", "--format=%(refname:short)", $"refs/heads/{name}").StandardOutput.Trim();

    private string Upstream(string branch) =>
        _repo.Run("for-each-ref", "--format=%(upstream)", $"refs/heads/{branch}").StandardOutput.Trim();
}
