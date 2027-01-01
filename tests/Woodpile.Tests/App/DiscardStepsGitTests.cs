using Woodpile.Git.Ops;
using Woodpile.Platform.Shell;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

// A discard has several steps: the bin, the index, the restore. Something can happen between any two of them.
[Trait("Category", "Integration")]
public sealed class DiscardStepsGitTests : IDisposable
{
    private static readonly string Bin = PlatformShell.TrashName;

    private readonly TempRepo _repo = new();
    private readonly Dictionary<string, string> _bin = [];

    public DiscardStepsGitTests()
    {
        SharedStart.CopyTo(_repo, nameof(DiscardStepsGitTests), repo =>
        {
            repo.Run("config", "core.autocrlf", "false");
            repo.WriteFile("a.txt", "original");
            repo.WriteFile("b.txt", "original");
            repo.Commit("initial");
        });
        _repo.WriteFile("a.txt", "edited a");
        _repo.WriteFile("b.txt", "edited b");
        _repo.WriteFile("new1.txt", "new 1");
        _repo.WriteFile("new2.txt", "new 2");
        _repo.Run("add", "-N", "new2.txt");
    }

    public void Dispose() => _repo.Dispose();

    [Theory]
    [InlineData(false, "new1.txt")]
    [InlineData(false, "new2.txt")]
    [InlineData(false, "update-index")]
    [InlineData(false, "restore")]
    [InlineData(true, "new1.txt")]
    [InlineData(true, "new2.txt")]
    [InlineData(true, "update-index")]
    [InlineData(true, "restore")]
    public async Task Cancel_AfterTheFirstChange_FinishesTheDiscard(bool all, string at)
    {
        using var cancellation = new CancellationTokenSource();

        await DiscardAsync(all, step => { if (step == at) { cancellation.Cancel(); } }, cancellation.Token);

        Assert.True(cancellation.IsCancellationRequested);
        Assert.Equal("new 1", _bin["new1.txt"]);
        Assert.Equal("new 2", _bin["new2.txt"]);
        Assert.Empty(_repo.Run("status", "--porcelain").StandardOutput);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancel_BeforeTheFirstChange_ChangesNothing(bool all)
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DiscardAsync(all, _ => { }, new CancellationToken(canceled: true)));

        Assert.Empty(_bin);
        AssertEditsAreOnDisk();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BinFails_AtTheFirstFile_SaysThatNothingWasDiscarded(bool all)
    {
        var error = await FailAsync(all, "new1.txt");

        Assert.Equal($"Nothing was discarded. 'new1.txt' was not moved to the {Bin}.\nThe bin is full.", error);
        Assert.Empty(_bin);
        AssertEditsAreOnDisk();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BinFails_AtALaterFile_SaysWhatIsInTheBin(bool all)
    {
        var error = await FailAsync(all, "new2.txt");

        Assert.Equal(
            $"The discard is not complete. 1 of 2 new files is in the {Bin}. 'new2.txt' was not moved to the {Bin}. "
            + "The edits in the tracked files were not discarded.\nThe bin is full.",
            error);
        Assert.Equal(["new1.txt"], _bin.Keys);
        Assert.Equal("new 2", Read("new2.txt"));
        AssertEditsAreOnDisk();
    }

    [Theory]
    [InlineData(false, "update-index", "The edits in the tracked files were not discarded.")]
    [InlineData(true, "update-index", "The edits in the tracked files were not discarded.")]
    [InlineData(false, "restore", "Git did not restore every file. The list of changes shows what is left.")]
    [InlineData(true, "restore", "Git did not restore every file. The list of changes shows what is left.")]
    public async Task GitFails_SaysWhatIsDone(bool all, string at, string notDone)
    {
        var error = await FailAsync(all, at);

        Assert.StartsWith($"The discard is not complete. 2 new files are in the {Bin}. {notDone}\n", error);
        Assert.Contains("index.lock", error);
        Assert.Equal(["new1.txt", "new2.txt"], _bin.Keys.Order());
        AssertEditsAreOnDisk();
    }

    [Theory]
    [InlineData(false, "new1.txt")]
    [InlineData(false, "update-index")]
    [InlineData(true, "new1.txt")]
    [InlineData(true, "update-index")]
    public async Task FileSavedBeforeTheRestore_KeepsTheEditAndIsNamed(bool all, string at)
    {
        var error = await Assert.ThrowsAsync<DiscardException>(
            () => DiscardAsync(all, step => { if (step == at) { _repo.WriteFile("a.txt", "saved during the discard"); } }, TestContext.Current.CancellationToken));

        Assert.Equal(
            "'a.txt' changed on disk during the discard, so it was not discarded. Everything else was discarded.",
            error.Message);
        Assert.Equal("saved during the discard", Read("a.txt"));
        Assert.Equal(" M a.txt", _repo.Run("status", "--porcelain").StandardOutput.TrimEnd());
        Assert.Equal(["new1.txt", "new2.txt"], _bin.Keys.Order());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NewFolderBeforeTheRestore_WhereADeletedFileWas_KeepsItsFiles(bool all)
    {
        File.Delete(Full("a.txt"));

        var error = await Assert.ThrowsAsync<DiscardException>(
            () => DiscardAsync(all, step => { if (step == "new2.txt") { _repo.WriteFile("a.txt/work.txt", "new work"); } }, TestContext.Current.CancellationToken));

        Assert.StartsWith("'a.txt' changed on disk during the discard", error.Message);
        Assert.Equal("new work", Read("a.txt/work.txt"));
        Assert.Equal("original", Read("b.txt"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FileSavedBeforeTheRestore_AndGitFails_NamesBoth(bool all)
    {
        var error = await Assert.ThrowsAsync<DiscardException>(() => DiscardAsync(all, step =>
        {
            if (step == "update-index")
            {
                _repo.WriteFile("a.txt", "saved during the discard");
            }
            else if (step == "restore")
            {
                _repo.WriteFile(".git/index.lock", string.Empty);
            }
        }, TestContext.Current.CancellationToken));

        Assert.Contains("Git did not restore every file.", error.Message);
        Assert.Contains("'a.txt' changed on disk during the discard", error.Message);
        Assert.Equal("saved during the discard", Read("a.txt"));
        Assert.Equal("edited b", Read("b.txt"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FileSavedBeforeTheRestore_WhenOnlyTheIndexChanged_SaysThatTheRestWasDiscarded(bool all)
    {
        var error = await DiscardOnlyFromIndexAsync(all, () => _repo.WriteFile("a.txt", "saved during the discard"));

        Assert.Equal(
            "'a.txt' changed on disk during the discard, so it was not discarded. Everything else was discarded.",
            error.Message);
    }

    [NeedsTheory(MachineAbility.DenyList)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailureAfterTheIndexStep_SaysThatTheIndexChanged(bool all)
    {
        File.Delete(Full("a.txt"));
        var folder = Full("a.txt/closed");
        try
        {
            var error = await DiscardOnlyFromIndexAsync(all, () =>
            {
                Directory.CreateDirectory(folder);
                FolderAccess.DenyList(folder);
            });

            Assert.StartsWith(
                "The discard is not complete. 1 new file was removed from the index. "
                + "The edits in the tracked files were not discarded.\n",
                error.Message);
        }
        finally
        {
            FolderAccess.Reset(folder);
        }
    }

    // "new2.txt" has an index entry and is not on disk, so nothing goes to the bin.
    private async Task<DiscardException> DiscardOnlyFromIndexAsync(bool all, Action afterIndexStarts)
    {
        File.Delete(Full("new2.txt"));
        var session = await RepoSession.OpenAsync(_repo.Runner, _repo.RepoPath);
        var ops = new DiscardOps(session, new StepShell(_ => { }, _bin));
        var shown = ops.ReadStamps(["a.txt"], []);
        void OnOutput(string text)
        {
            if (text.StartsWith('$') && text.Contains(" update-index "))
            {
                afterIndexStarts();
            }
        }

        return await Assert.ThrowsAsync<DiscardException>(() => all
            ? ops.DiscardAllAsync(["a.txt", "new2.txt"], [], shown, OnOutput)
            : ops.DiscardAsync(["a.txt"], [], [], ["new2.txt"], shown, OnOutput));
    }

    [NeedsTheory(MachineAbility.LockFile)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LockedFile_KeepsItsEditAndIsNamed(bool all)
    {
        DiscardException error;
        using (new FileStream(Full("a.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            error = await Assert.ThrowsAsync<DiscardException>(() => DiscardAsync(all, _ => { }));
        }

        Assert.Contains("Git did not restore every file.", error.Message);
        Assert.Contains("'a.txt'", error.Message);
        Assert.Equal("edited a", Read("a.txt"));
        Assert.Equal("original", Read("b.txt"));
    }

    private void AssertEditsAreOnDisk()
    {
        Assert.Equal("edited a", Read("a.txt"));
        Assert.Equal("edited b", Read("b.txt"));
    }

    private async Task<string> FailAsync(bool all, string at)
    {
        var error = await Assert.ThrowsAsync<DiscardException>(() => DiscardAsync(all, step =>
        {
            if (step != at)
            {
                return;
            }

            if (step.EndsWith(".txt", StringComparison.Ordinal))
            {
                throw new IOException("The bin is full.");
            }

            // Another git process takes the index.
            _repo.WriteFile(".git/index.lock", string.Empty);
        }));
        return error.Message;
    }

    /// <param name="onStep">Runs before each step. It gets the name of the file for the bin, or the git command.</param>
    private async Task DiscardAsync(bool all, Action<string> onStep, CancellationToken cancellationToken = default)
    {
        var session = await RepoSession.OpenAsync(_repo.Runner, _repo.RepoPath, cancellationToken: cancellationToken);
        var ops = new DiscardOps(session, new StepShell(onStep, _bin));
        var shown = ops.ReadStamps(["a.txt", "b.txt"], []);
        void OnOutput(string text)
        {
            if (new[] { "update-index", "restore" }.FirstOrDefault(command => text.StartsWith('$') && text.Contains($" {command} ")) is { } step)
            {
                onStep(step);
            }
        }

        string[] newFiles = ["new1.txt", "new2.txt"];
        await (all
            ? ops.DiscardAllAsync(["a.txt", "b.txt", .. newFiles], newFiles, shown, OnOutput, cancellationToken)
            : ops.DiscardAsync(["a.txt", "b.txt"], newFiles, [], ["new2.txt"], shown, OnOutput, cancellationToken));
    }

    private string Full(string path) => Path.Combine(_repo.RepoPath, path);

    private string Read(string path) => File.ReadAllText(Full(path));

    // Never the real bin of this computer.
    private sealed class StepShell(Action<string> onStep, Dictionary<string, string> bin) : IPlatformShell
    {
        public void OpenFolder(string path) { }

        public void OpenFile(string path) { }

        public void OpenUrl(string url) { }

        public void OpenInEditor(string? command, string path) { }

        public void OpenTerminal(string path, string? command = null) { }

        public void DeleteToRecycleBin(string path)
        {
            var name = Path.GetFileName(path);
            onStep(name);
            bin[name] = File.ReadAllText(path);
            File.Delete(path);
        }

        public void AllowSetForegroundWindow(int processId) { }
    }
}
