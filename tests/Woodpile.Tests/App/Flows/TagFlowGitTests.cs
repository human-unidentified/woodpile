using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Platform.Storage;
using Woodpile.Platform.Text;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;
using Woodpile.Tests.Git.Ops;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class TagFlowGitTests : IDisposable
{
    private const string Remote = "origin";
    private const string NotTheSameError = "The tag 'v1' on origin is not the same as your local tag, or it is not there. Woodpile did not delete it. Your local tag is kept. Fetch with all tags first, then check the tag. To delete only the local tag, clear 'Also delete on origin'.";

    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-tag-").FullName;
    private readonly string _remotePath;
    private readonly SettingsStore _store;
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;

    public TagFlowGitTests()
    {
        _remotePath = RemoteTestHelpers.CreateBareRemote();
        _store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        SharedStart.CopyTo(_repo, nameof(TagFlowGitTests), repo =>
        {
            repo.WriteFile("a.txt", "first");
            repo.Commit("Add a file");
        });
    }

    public void Dispose()
    {
        _tab.Dispose();
        _repo.Dispose();
        RemoteTestHelpers.DeleteDirectory(_remotePath);
        TestDirectory.Delete(_folder);
    }

    private async Task OpenAsync()
    {
        _main = TestMainViewModel.Create(_store, _ui, _dialogs);
        _main.PersistPreferences();
        _tab = await TestTab.OpenAsync(_repo, _ui);
        _main.Tabs.Add(_tab);
        _main.ActiveTab = _tab;
        // Becoming the active tab turns the watcher on again; these tests drive refreshes themselves.
        _tab.SetRefreshMode(RefreshMode.Paused);
    }

    private async Task AddRemoteAsync()
    {
        _repo.Run("remote", "add", Remote, _remotePath);
        await _tab.RefreshInfoAsync();
    }

    [Fact]
    public Task CreateForSelectedCommit_Cancel_AddsNothingAndSavesNothing() => UiThread.Run(async () =>
    {
        await OpenAsync();
        var first = _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        _repo.WriteFile("b.txt", "second");
        _repo.Commit("Second commit");
        await _tab.LoadHistoryAsync();
        await _tab.SelectCommitByShaAsync(first);
        var selected = _tab.CommitDetails.SelectedCommit!;
        Assert.Equal(first, selected.Sha);
        var settings = ReadSettings();
        _dialogs.Answer(null);

        await _main.Tags.CreateAsync(_tab, useSelectedCommit: true);

        var request = Assert.IsType<NewTagDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal((selected.ShortSha, selected.Subject), (request.ShortSha, request.Subject));
        Assert.Null(request.PushRemote);
        Assert.Empty(request.ExistingTagNames);
        Assert.NotNull(request.ValidateName);
        Assert.True(await request.ValidateName!("v1", CancellationToken.None));
        Assert.False(await request.ValidateName!("bad..name", CancellationToken.None));
        Assert.Equal(string.Empty, _repo.Run("tag", "--list").StandardOutput.Trim());
        Assert.Equal(string.Empty, _tab.Progress.Title);
        Assert.Equal(settings, ReadSettings());
    });

    [Fact]
    public Task CreateForHead_IgnoresSelectedOlderCommit_AndCreatesAnnotatedTag() => UiThread.Run(async () =>
    {
        await OpenAsync();
        var first = _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        _repo.WriteFile("b.txt", "second");
        _repo.Commit("Second commit");
        var head = _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        await _tab.LoadHistoryAsync();
        await _tab.SelectCommitByShaAsync(first);
        Assert.Equal(first, _tab.CommitDetails.SelectedCommit?.Sha);
        _dialogs.Answer(new NewTagDialogResult("v1", "Release 1", PushToRemote: false));

        await _main.Tags.CreateAsync(_tab, useSelectedCommit: false);

        var request = Assert.IsType<NewTagDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal((ShaText.ShortSha(head), "Second commit"), (request.ShortSha, request.Subject));
        Assert.Equal(head, _repo.Run("rev-parse", "v1^{commit}").StandardOutput.Trim());
        Assert.Equal("tag", _repo.Run("cat-file", "-t", "v1").StandardOutput.Trim());
        Assert.Equal("Release 1", _repo.Run("tag", "--list", "--format=%(contents:subject)", "v1").StandardOutput.Trim());
        Assert.False(_tab.Progress.IsVisible);
        Assert.Null(_tab.Progress.Error);
    });

    [Fact]
    public Task CreateForExplicitCommit_ShowsThatCommit() => UiThread.Run(async () =>
    {
        await OpenAsync();
        var head = _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var shortSha = ShaText.ShortSha(head);
        _dialogs.Answer(null);

        await _main.Tags.CreateAsync(_tab, head, shortSha, "Add a file");

        var request = Assert.IsType<NewTagDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal((shortSha, "Add a file"), (request.ShortSha, request.Subject));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Create_WithRemote_PushesTheTagOnlyWhenChosen(bool pushToRemote) => UiThread.Run(async () =>
    {
        await OpenAsync();
        await AddRemoteAsync();
        _dialogs.Answer(new NewTagDialogResult("v1", string.Empty, pushToRemote));

        await _main.Tags.CreateAsync(_tab, useSelectedCommit: true);

        var request = Assert.IsType<NewTagDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal(Remote, request.PushRemote);
        Assert.Equal(_repo.Run("rev-parse", "HEAD").StandardOutput.Trim(), _repo.Run("rev-parse", "v1").StandardOutput.Trim());
        Assert.Equal(pushToRemote, RemoteRefs().Contains("refs/tags/v1"));
        Assert.False(_tab.Progress.IsVisible);
        Assert.Null(_tab.Progress.Error);
    });

    [Fact]
    public Task Create_WithBlankName_ShowsTheErrorAndAddsNothing() => UiThread.Run(async () =>
    {
        await OpenAsync();
        _dialogs.Answer(new NewTagDialogResult(" ", string.Empty, PushToRemote: false));
        _dialogs.Answer(FakeDialogs.Close);

        await _main.Tags.CreateAsync(_tab, useSelectedCommit: true);

        Assert.IsType<NewTagDialogRequest>(_dialogs.Shown[0]);
        Assert.Equal(new ShownError("New tag", "Tag name is required."), _dialogs.Shown[1]);
        Assert.Equal(string.Empty, _repo.Run("tag", "--list").StandardOutput.Trim());
        Assert.False(_tab.Progress.IsVisible);
    });

    [Fact]
    public Task Delete_Cancel_KeepsTheTagAndSavesNothing() => UiThread.Run(async () =>
    {
        await OpenAsync();
        await AddRemoteAsync();
        _repo.Run("tag", "v1");
        var settings = ReadSettings();
        _dialogs.Answer(null);

        await _main.Tags.DeleteAsync(_tab, "v1");

        Assert.Equal(new DeleteTagDialogRequest("v1", Remote), Assert.Single(_dialogs.Shown));
        Assert.Equal("v1", _repo.Run("tag", "--list").StandardOutput.Trim());
        Assert.Equal(string.Empty, _tab.Progress.Title);
        Assert.Equal(settings, ReadSettings());
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Delete_Confirm_DeletesTheTagAndOnRemoteWhenChosen(bool deleteOnRemote) => UiThread.Run(async () =>
    {
        await OpenAsync();
        await AddRemoteAsync();
        _repo.Run("tag", "v1");
        _repo.Run("push", "--quiet", Remote, "v1");
        Assert.Contains("refs/tags/v1", RemoteRefs());
        _dialogs.Answer(new DeleteTagDialogResult(deleteOnRemote));

        await _main.Tags.DeleteAsync(_tab, "v1", Remote);

        Assert.Equal(new DeleteTagDialogRequest("v1", Remote), Assert.Single(_dialogs.Shown));
        Assert.Equal(string.Empty, _repo.Run("tag", "--list").StandardOutput.Trim());
        Assert.Equal(!deleteOnRemote, RemoteRefs().Contains("refs/tags/v1"));
        Assert.False(_tab.Progress.IsVisible);
        Assert.Null(_tab.Progress.Error);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Delete_AnnotatedTag_DeletesOnRemoteOnlyWhenItIsTheSame(bool movedOnRemote) => UiThread.Run(async () =>
    {
        await OpenAsync();
        await AddRemoteAsync();
        _repo.Run("tag", "-a", "-m", "Release 1", "v1");
        _repo.Run("push", "--quiet", Remote, "v1");
        if (movedOnRemote)
        {
            // The same commit under another tag object: only the object of the ref tells them apart.
            _repo.Run("tag", "-a", "-m", "Release 1 again", "other", "HEAD");
            _repo.Run("push", "--quiet", "--force", Remote, "refs/tags/other:refs/tags/v1");
        }

        _dialogs.Answer(new DeleteTagDialogResult(DeleteOnRemote: true));

        await _main.Tags.DeleteAsync(_tab, "v1", Remote);

        Assert.Equal(movedOnRemote, RemoteRefs().Contains("refs/tags/v1"));
        Assert.Equal(movedOnRemote ? "v1" : string.Empty, _repo.Run("tag", "--list", "v1").StandardOutput.Trim());
        Assert.Equal(movedOnRemote ? NotTheSameError : null, _tab.Progress.Error);
    });

    [Fact]
    public Task Delete_TagThatIsNotOnTheRemote_KeepsTheLocalTag() => UiThread.Run(async () =>
    {
        await OpenAsync();
        await AddRemoteAsync();
        _repo.Run("tag", "v1");
        _dialogs.Answer(new DeleteTagDialogResult(DeleteOnRemote: true));

        await _main.Tags.DeleteAsync(_tab, "v1", Remote);

        Assert.Equal("v1", _repo.Run("tag", "--list").StandardOutput.Trim());
        Assert.Equal(NotTheSameError, _tab.Progress.Error);
    });

    [Fact]
    public Task Delete_RemoteRejects_KeepsBothTagsAndSaysSo() => UiThread.Run(async () =>
    {
        await OpenAsync();
        await AddRemoteAsync();
        _repo.Run("tag", "v1");
        _repo.Run("push", "--quiet", Remote, "v1");
        RemoteTestHelpers.RejectPushes(_remotePath);
        _dialogs.Answer(new DeleteTagDialogResult(DeleteOnRemote: true));

        await _main.Tags.DeleteAsync(_tab, "v1", Remote);

        Assert.Equal("v1", _repo.Run("tag", "--list").StandardOutput.Trim());
        Assert.Contains("refs/tags/v1", RemoteRefs());
        Assert.Contains("[remote rejected] (pre-receive hook declined)", _tab.Progress.Error);
        Assert.Contains("Your local tag is kept.", _tab.Progress.Error);
    });

    [Fact]
    public Task CheckoutDetached_Cancel_KeepsTheBranchAndSavesNothing() => UiThread.Run(async () =>
    {
        await OpenAsync();
        var head = _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var settings = ReadSettings();
        _dialogs.Answer(false);

        await _main.Tags.CheckoutDetachedAsync(_tab, "v1", head);

        Assert.Equal(
            new ConfirmRequest(
                "Checkout detached",
                "Switch to detached HEAD at v1?",
                null,
                "Checkout",
                Dangerous: false),
            Assert.Single(_dialogs.Shown));
        Assert.Equal("main", CurrentBranch());
        Assert.Equal(string.Empty, _tab.Progress.Title);
        Assert.Equal(settings, ReadSettings());
    });

    [Fact]
    public Task CheckoutDetached_Confirm_SwitchesToTheTagCommit() => UiThread.Run(async () =>
    {
        await OpenAsync();
        var first = _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        _repo.Run("tag", "v1");
        _repo.WriteFile("b.txt", "second");
        _repo.Commit("Second commit");
        _dialogs.Answer(true);

        await _main.Tags.CheckoutDetachedAsync(_tab, "v1", first);

        Assert.Equal("HEAD", CurrentBranch());
        Assert.Equal(first, _repo.Run("rev-parse", "HEAD").StandardOutput.Trim());
        Assert.False(_tab.Progress.IsVisible);
        Assert.Null(_tab.Progress.Error);
    });

    [Fact]
    public Task Push_PushesTheTagToTheRemote() => UiThread.Run(async () =>
    {
        await OpenAsync();
        await AddRemoteAsync();
        _repo.Run("tag", "v1");

        await _main.Tags.PushAsync(_tab, "v1", Remote);

        Assert.Empty(_dialogs.Shown);
        Assert.Contains("refs/tags/v1", RemoteRefs());
        Assert.Equal(ProgressKind.Network, _tab.Progress.Kind);
        Assert.Null(_tab.Progress.Error);
    });

    private string CurrentBranch() => _repo.Run("rev-parse", "--abbrev-ref", "HEAD").StandardOutput.Trim();

    private string ReadSettings() => File.ReadAllText(_store.SettingsPath);

    private string[] RemoteRefs() =>
        _repo.Run("-C", _remotePath, "for-each-ref", "--format=%(refname)").StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
