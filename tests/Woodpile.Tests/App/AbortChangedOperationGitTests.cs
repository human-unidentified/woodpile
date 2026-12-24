using Woodpile.App.ViewModels;
using Woodpile.Git.Running;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

// The user works in a terminal while the question "Abort?" is open.
[Trait("Category", "Integration")]
public sealed class AbortChangedOperationGitTests : IAsyncLifetime
{
    private readonly TempRepo _repo = ConflictRepo.Create();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-abort-").FullName;
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();
    private RepoTabViewModel _tab = null!;
    private OperationRunner _runner = null!;

    public async Task InitializeAsync()
    {
        var main = TestMainViewModel.Create(new SettingsStore(Path.Combine(_folder, "settings.json")), _ui, _dialogs);
        _runner = new OperationRunner(main, _dialogs, (_, _) => { });
        _tab = await TestTab.OpenAsync(_repo, _ui);
        main.Tabs.Add(_tab);
    }

    public Task DisposeAsync()
    {
        _tab.Dispose();
        _repo.Dispose();
        TestDirectory.Delete(_folder);
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData("merge", false)]
    [InlineData("merge", true)]
    [InlineData("rebase", true)]
    public async Task AnotherMergeStartsDuringTheQuestion_IsNotAborted(string first, bool tabRefreshes)
    {
        ConflictRepo.RunConflict(_repo, first, "one");
        await _tab.ShowCurrentStatusAsync();
        _dialogs.Answer(true, () =>
        {
            _repo.Run(first, "--abort");
            ConflictRepo.RunConflict(_repo, "merge", "two");
            if (tabRefreshes)
            {
                _tab.ShowCurrentStatusAsync().GetAwaiter().GetResult();
            }
        });

        await _runner.ConfirmAndAbortAsync(_tab);

        Assert.Equal(_repo.Run("rev-parse", "two").StandardOutput, _repo.Run("rev-parse", "MERGE_HEAD").StandardOutput);
        Assert.Contains("nothing was done", _tab.Progress.Error);
        Assert.Equal("merge", _tab.AbortOperationName);
    }
}
