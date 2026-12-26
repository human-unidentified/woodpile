using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.SubmoduleTestHelpers;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class SubmoduleFlowGitTests : IDisposable
{
    private readonly TempRepo _child = CreateChild();
    private readonly TempRepo _repo;
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-submodule-").FullName;
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly string _recorded;
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;

    public SubmoduleFlowGitTests()
    {
        _repo = CreateParentWithSubmodule(_child);
        _repo.Run("-C", SubmodulePath, "switch", "--quiet", "--detach");
        _recorded = Head();
    }

    public void Dispose()
    {
        _tab?.Dispose();
        _repo.Dispose();
        _child.Dispose();
        TestDirectory.Delete(_folder);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UpdateThatLeavesACommit_Asks(bool confirm)
    {
        var head = CommitInSubmodule();
        await OpenAsync();
        _dialogs.Answer(confirm);

        await _main.Submodule.UpdateAsync(_tab);

        var request = Assert.IsType<ConfirmRequest>(Assert.Single(_dialogs.Shown));
        Assert.True(request.Dangerous);
        Assert.Equal([$"{head[..7]} {SubmodulePath}"], request.Items);
        Assert.Equal(confirm ? _recorded : head, Head());
    }

    [Fact]
    public async Task UpdateThatLeavesNothing_AsksNothing()
    {
        CommitInSubmodule();
        _repo.Run("-C", SubmodulePath, "branch", "kept");
        await OpenAsync();

        await _main.Submodule.UpdateAsync(_tab);

        Assert.Empty(_dialogs.Shown);
        Assert.Equal(_recorded, Head());
    }

    [Fact]
    public async Task CommitDuringTheQuestion_StopsTheUpdate()
    {
        CommitInSubmodule();
        await OpenAsync();
        var late = string.Empty;
        _dialogs.Answer(true, () => late = CommitInSubmodule());

        await _main.Submodule.UpdateAsync(_tab);

        Assert.StartsWith("Nothing was updated. ", _tab.Progress.Error);
        Assert.Equal(late, Head());
    }

    private async Task OpenAsync()
    {
        _main = TestMainViewModel.Create(new SettingsStore(Path.Combine(_folder, "settings.json")), _ui, _dialogs);
        _tab = await TestTab.OpenAsync(_repo, _ui);
        _main.Tabs.Add(_tab);
        _main.ActiveTab = _tab;
    }

    private string CommitInSubmodule()
    {
        _repo.Run(
            "-C", SubmodulePath, "-c", "user.name=Test", "-c", "user.email=test@example.com",
            "commit", "--quiet", "--allow-empty", "-m", "Only here");
        return Head();
    }

    private string Head() => _repo.Run("-C", SubmodulePath, "rev-parse", "HEAD").StandardOutput.Trim();
}
