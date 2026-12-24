using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

/// <summary>What the status refresh costs while the notice about hidden changes shows.</summary>
[Trait("Category", "Integration")]
public sealed class HiddenRefreshGitTests : IDisposable
{
    // More files make the first load, which reads file by file, slow on a busy machine.
    private const int Files = 10;

    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new();
    private readonly DiffLog _log = new();

    public HiddenRefreshGitTests()
    {
        _repo.Run("config", "core.autocrlf", "false");
        WriteAll("one\ntwo\n");
        _repo.Commit("Add files");
        WriteAll("one  \ntwo\n");
    }

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task OneRefresh_ReadsAllFilesWithOneDiffPerMode()
    {
        using var tab = await SelectAllAsync();
        _log.Diffs = 0;

        await tab.RefreshStatusAsync();
        await _ui.WaitForObservedAsync();

        Assert.Equal(2, _log.Diffs);
        Assert.NotNull(tab.ChangesDiffHiddenNotice);
    }

    [Fact]
    public void ManyLongPaths_AreSplitIntoCommandLinesThatWindowsTakes()
    {
        var changes = Enumerable.Range(0, 500)
            .Select(i => new FileChangeItem($"{new string('a', 200)}{i}", null, 'M', false))
            .ToList();

        var batches = HiddenChangesCheck.Batches(changes).ToList();

        Assert.Equal(changes, batches.SelectMany(batch => batch));
        Assert.All(batches, batch => Assert.True(batch.Sum(change => change.Path.Length + 3) <= HiddenChangesCheck.MaxPathsLength));
        Assert.True(batches.Count > 1);
    }

    private async Task<RepoTabViewModel> SelectAllAsync()
    {
        var git = (await new GitLocator().LocateAsync()).ExecutablePath;
        var tab = await TestTab.OpenAsync(_repo, _ui, runner: new GitRunner(git, _log));
        tab.DiffWhitespace = DiffWhitespace.IgnoreAll;
        await tab.RefreshStatusAsync();
        tab.SelectChangeRows(false, [.. tab.UnstagedRows!.Cast<ITreeRow>()], added: null);
        await _ui.WaitForObservedAsync();
        Assert.Equal(Files, tab.SelectedChanges.Count);
        Assert.NotNull(tab.ChangesDiffHiddenNotice);
        return tab;
    }

    private void WriteAll(string content)
    {
        for (var i = 0; i < Files; i++)
        {
            _repo.WriteFile($"file{i:00}.txt", content);
        }
    }

    private sealed class DiffLog : ICommandLog
    {
        private int _diffs;

        public int Diffs
        {
            get => Volatile.Read(ref _diffs);
            set => Volatile.Write(ref _diffs, value);
        }

        public void Log(CommandLogEntry entry)
        {
            if (entry.Arguments.Contains("diff") && entry.Arguments.Contains("--no-ext-diff"))
            {
                Interlocked.Increment(ref _diffs);
            }
        }
    }
}
