using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;
using Woodpile.Tests.Git.Ops;

namespace Woodpile.Tests.App;

/// <summary>A status refresh with the same selection: the pane shows what is on disk now, and it reads only what changed.</summary>
[Trait("Category", "Integration")]
public sealed class ChangesRefreshGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new();
    private readonly GitCalls _git = new();
    private RepoTabViewModel? _tab;
    private int _writes;

    public ChangesRefreshGitTests() =>
        SharedStart.CopyTo(_repo, nameof(ChangesRefreshGitTests), repo => repo.Run("config", "core.autocrlf", "false"));

    public void Dispose()
    {
        _git.Open();
        _tab?.Dispose();
        _repo.Dispose();
    }

    [Fact]
    public Task UntrackedFile_ShowsTheNewText() => UiThread.Run(async () =>
    {
        Write("new.txt", "before\n");
        await SelectAsync("new.txt");
        Assert.Contains("before", Texts);

        Write("new.txt", "after!\n");
        await RefreshAsync();

        Assert.Equal(["after!"], Texts);
    });

    [Fact]
    public Task UntrackedFile_ThatGrowsOverTheLimit_AndShrinksAgain() => UiThread.Run(async () =>
    {
        Write("new.txt", "small\n");
        await SelectAsync("new.txt");

        Write("new.txt", new string('x', 2 * 1024 * 1024));
        await RefreshAsync();
        Assert.Equal("new.txt (file larger than 1 MB)", _tab!.ChangesDiffHeader);
        Assert.Empty(Texts);

        Write("new.txt", "small again\n");
        await RefreshAsync();
        Assert.Equal("new.txt", _tab.ChangesDiffHeader);
        Assert.Equal(["small again"], Texts);
    });

    [Fact]
    public Task UntrackedFile_SelectionTellsTheViewThatTheButtonDeletes() => UiThread.Run(async () =>
    {
        Write("new.txt", "new\n");
        await SelectAsync("new.txt");
        var labels = new List<string>();
        _tab!.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RepoTabViewModel.SelectedDiscardActionLabel))
            {
                labels.Add(_tab.SelectedDiscardActionLabel);
            }
        };

        _tab.SelectChangeRows(false, [], added: null);
        var row = _tab.UnstagedRows!.OfType<ChangeFileRow>().Single(row => row.File.Path == "new.txt");
        _tab.SelectChangeRows(false, [row], added: null);
        await _ui.WaitForObservedAsync();

        Assert.Equal("Delete", labels.LastOrDefault());
    });

    [Fact]
    public Task UntrackedFolder_StaysTheSame() => UiThread.Run(async () =>
    {
        Write("folder/a.txt", "a\n");
        await SelectAsync("folder/");
        var lines = _tab!.ChangesDiffLines;

        Write("folder/b.txt", "b\n");
        await RefreshAsync();

        Assert.Equal("folder/ (untracked folder)", _tab.ChangesDiffHeader);
        Assert.Same(lines, _tab.ChangesDiffLines);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task BinaryFile_ShowsTheNewSize(bool tracked) => UiThread.Run(async () =>
    {
        if (tracked)
        {
            Write("data.bin", "\0");
            _repo.Commit("Add a binary file");
        }

        Write("data.bin", "\0one");
        await SelectAsync("data.bin");
        Assert.Equal(["Binary file, 4 bytes"], Texts);

        Write("data.bin", "\0longer");
        await RefreshAsync();

        Assert.Equal(["Binary file, 7 bytes"], Texts);
    });

    [Fact]
    public Task Submodule_ShowsTheNewCommit() => UiThread.Run(async () =>
    {
        using var child = SubmoduleTestHelpers.CreateChild();
        using var parent = SubmoduleTestHelpers.CreateParentWithSubmodule(child);
        SubmoduleTestHelpers.MoveSubmoduleToNewCommit(parent, child);
        await SelectAsync(SubmoduleTestHelpers.SubmodulePath, repo: parent);

        child.WriteFile("child.txt", "three");
        child.Commit("Child third");
        var sha = child.Run("rev-parse", "HEAD").StandardOutput.Trim();
        parent.Run("-C", SubmoduleTestHelpers.SubmodulePath, "fetch", "--quiet", "origin");
        parent.Run("-C", SubmoduleTestHelpers.SubmodulePath, "checkout", "--quiet", sha);
        await RefreshAsync();

        Assert.Contains(sha, Texts[0]);
        Assert.Contains(Texts, text => text.EndsWith("Child third", StringComparison.Ordinal));

        _git.Clear();
        await RefreshAsync();
        Assert.Empty(_git.Reads);

        // On a branch, HEAD itself does not change.
        parent.Run("-C", SubmoduleTestHelpers.SubmodulePath, "checkout", "--quiet", "-B", "work");
        await RefreshAsync();
        parent.Run(
            "-C", SubmoduleTestHelpers.SubmodulePath, "-c", "user.name=Test", "-c", "user.email=test@example.com",
            "commit", "--quiet", "--allow-empty", "-m", "Local work");
        await RefreshAsync();
        Assert.Contains(Texts, text => text.EndsWith("Local work", StringComparison.Ordinal));
    });

    [Fact]
    public Task Conflict_ShowsTheEditedFile() => UiThread.Run(async () =>
    {
        Write("a.txt", "base\n");
        _repo.Commit("Base");
        _repo.Run("switch", "--quiet", "-c", "other");
        Write("a.txt", "theirs\n");
        _repo.Commit("Theirs");
        _repo.Run("switch", "--quiet", "main");
        Write("a.txt", "ours\n");
        _repo.Commit("Ours");
        Assert.Throws<GitException>(() => _repo.Run("merge", "other"));
        await SelectAsync("a.txt");
        Assert.Contains("ours", Texts);

        Write("a.txt", "resolved\n");
        await RefreshAsync();

        Assert.Equal(["resolved"], Texts);
    });

    [Fact]
    public Task RenamedFile_ShowsTheNewStagedText() => UiThread.Run(async () =>
    {
        Write("old.txt", "one\ntwo\nthree\nfour\nfive\n");
        _repo.Commit("Add a file");
        _repo.Run("mv", "old.txt", "new.txt");
        await SelectAsync("new.txt", isStaged: true);
        Assert.Contains("Renamed from old.txt", Assert.Single(Texts));

        Write("new.txt", "one\ntwo\nthree\nfour\nFIVE\n");
        _repo.Run("add", "new.txt");
        await RefreshAsync();

        Assert.Contains("FIVE", Texts);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task TextFile_ShowsTheNewText(bool isStaged) => UiThread.Run(async () =>
    {
        Write("a.txt", "one\n");
        _repo.Commit("Add a file");
        Change("two\n");
        await SelectAsync("a.txt", isStaged);

        Change("six\n");
        await RefreshAsync();

        Assert.Equal(["one", "six"], Texts[1..]);

        void Change(string text)
        {
            Write("a.txt", text);
            if (isStaged)
            {
                _repo.Run("add", "a.txt");
            }
        }
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task FailedLoad_ShowsTheFileWhenItCanBeRead(int files) => UiThread.Run(async () =>
    {
        Write("a.txt", "a\n");
        Write("b.txt", "b\n");
        await using (File.Open(Full("a.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await SelectAsync(files == 1 ? ["a.txt"] : ["a.txt", "b.txt"]);
            await RefreshAsync();
            Assert.Contains("Could not load the diff", _tab!.ChangesDiffHeader + string.Join('\n', Texts));
        }

        await RefreshAsync();

        Assert.Contains("a", Texts);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task SeveralFiles_ReadOnlyTheChangedOne(bool isStaged) => UiThread.Run(async () =>
    {
        await SelectManyAsync(8, isStaged);
        _git.Clear();

        Write("file07.txt", "edited\n");
        if (isStaged)
        {
            _repo.Run("add", "file07.txt");
        }

        await RefreshAsync();

        Assert.Contains("edited", Texts);
        Assert.Equal(8, _tab!.ChangesDiffLines!.Count(line => line.Kind == DiffLineKind.FileHeader));
        // One asks whether it is a submodule, one reads the diff.
        Assert.Equal(2, _git.Reads.Count);
    });

    [Fact]
    public Task SeveralFiles_WithoutAChange_StartNoGit() => UiThread.Run(async () =>
    {
        await SelectManyAsync(8);
        var lines = _tab!.ChangesDiffLines;
        _git.Clear();

        await RefreshAsync();
        await RefreshAsync();

        Assert.Empty(_git.Reads);
        Assert.Same(lines, _tab.ChangesDiffLines);
    });

    [Theory]
    [InlineData("new.txt")]
    [InlineData("data.bin")]
    [InlineData("a.txt")]
    public Task OneFile_WithoutAChange_StartsNoGit_AndATouchKeepsTheLines(string path) => UiThread.Run(async () =>
    {
        WriteOneOfEach();
        await SelectAsync(path);
        _tab!.SetWorkingDiffSelection([1, 2]);
        var (lines, selected) = (_tab.ChangesDiffLines, _tab.SelectedWorkingDiffLinesCount);
        Assert.Equal(path == "a.txt" ? 2 : 0, selected);
        _git.Clear();

        await RefreshAsync();
        Assert.Empty(_git.Reads);
        Assert.Same(lines, _tab.ChangesDiffLines);

        var replaced = 0;
        _tab.PropertyChanged += (_, args) => replaced += args.PropertyName == nameof(RepoTabViewModel.ChangesDiffLines) ? 1 : 0;
        File.SetLastWriteTimeUtc(Full(path), DateTime.UtcNow.AddMinutes(-5));
        await RefreshAsync();
        Assert.Equal(0, replaced);
        Assert.Same(lines, _tab.ChangesDiffLines);
        Assert.Equal(selected, _tab.SelectedWorkingDiffLinesCount);

        _git.Clear();
        await RefreshAsync();
        Assert.Empty(_git.Reads);
    });

    [Fact]
    public Task RefreshesDuringARun_AskForOneMoreRun() => UiThread.Run(async () =>
    {
        WriteOneOfEach();
        await SelectAsync("a.txt");
        _git.Clear();
        File.SetLastWriteTimeUtc(Full("a.txt"), DateTime.UtcNow.AddMinutes(-5));
        _git.Close();

        for (var i = 0; i < 5; i++)
        {
            await _tab!.RefreshStatusAsync();
        }

        _git.Open();
        await _ui.WaitForObservedAsync();

        // The second run finds the state that the first one accepted.
        Assert.Single(_git.Reads);
    });

    [Fact]
    public Task EditDuringARun_ShowsAfterTheRun() => UiThread.Run(async () =>
    {
        WriteOneOfEach();
        await SelectAsync("a.txt");
        _git.Clear();
        File.SetLastWriteTimeUtc(Full("a.txt"), DateTime.UtcNow.AddMinutes(-5));
        _git.Close();
        await _tab!.RefreshStatusAsync();
        // Git read the old text, and the run did not end yet.
        await WaitUntilAsync(() => _git.Reads.Count == 1);

        Write("a.txt", "edited\n");
        await _tab.RefreshStatusAsync();
        _git.Open();
        await _ui.WaitForObservedAsync();

        Assert.Contains("edited", Texts);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task EditDuringTheFirstLoad_ShowsAfterTheLoad(bool isStaged) => UiThread.Run(async () =>
    {
        Write("a.txt", "one\n");
        Write("b.txt", "one\n");
        _repo.Commit("Add files");
        Change("a.txt", "two\n");
        Change("b.txt", "two\n");
        _tab = await TestTab.OpenAsync(_repo, _ui, runner: new GitRunner(_repo.Runner.ExecutablePath, _git));
        await _tab.RefreshStatusAsync();
        var rows = (isStaged ? _tab.StagedRows : _tab.UnstagedRows)!.OfType<ChangeFileRow>().ToList<ITreeRow>();
        using var reading = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        _tab.ReadStamp = (path, version, staged, followsLink) =>
        {
            if (path.EndsWith("b.txt", StringComparison.Ordinal))
            {
                reading.Set();
                release.Wait(TimeSpan.FromSeconds(30));
            }

            return ChangeStamp.Read(path, version, staged, followsLink);
        };
        _tab.SelectChangeRows(isStaged, rows, added: null);
        // The load read the old text of the first file, and it did not end yet.
        await WaitUntilAsync(() => reading.IsSet);

        Change("a.txt", "edited\n");
        await _tab.RefreshStatusAsync();
        release.Set();
        await _ui.WaitForObservedAsync();

        Assert.Contains("edited", Texts);

        void Change(string path, string content)
        {
            Write(path, content);
            if (isStaged)
            {
                _repo.Run("add", path);
            }
        }
    });

    [Theory]
    [InlineData("big.txt")]
    [InlineData("gone.txt")]
    [InlineData("folder/")]
    public Task CancelledLoad_DoesNotWriteOverTheNewSelection(string first) => UiThread.Run(async () =>
    {
        Write("small.txt", "small\n");
        Write("big.txt", new string('x', 2 * 1024 * 1024));
        Write("gone.txt", "gone\n");
        Write("folder/a.txt", "a\n");
        await SelectAsync("small.txt");
        TestFileSystem.DeleteFile(Full("gone.txt"));
        using var reading = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        _tab!.ReadStamp = (path, version, isStaged, followsLink) =>
        {
            if (path == Path.Combine(_repo.RepoPath, first))
            {
                reading.Set();
                release.Wait(TimeSpan.FromSeconds(30));
            }

            return ChangeStamp.Read(path, version, isStaged, followsLink);
        };

        Select(first);
        await WaitUntilAsync(() => reading.IsSet);
        Select("small.txt");
        await WaitUntilAsync(() => _tab.ChangesDiffHeader == "small.txt" && _tab.ChangesDiffLines is { Count: 1 });
        release.Set();
        await _ui.WaitForObservedAsync();

        Assert.Equal("small.txt", _tab.ChangesDiffHeader);
        Assert.Equal(["small"], Texts);

        void Select(string path)
        {
            var row = _tab.UnstagedRows!.OfType<ChangeFileRow>().Single(row => row.File.Path == path);
            _tab.SelectChangeRows(isStaged: false, [row], row);
        }
    });

    // The attributes change the diff, and the file and the index stay the same.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task RefreshByTheUser_ReadsAFileThatLooksTheSame(int files) => UiThread.Run(async () =>
    {
        WriteOneOfEach();
        await SelectAsync(files == 1 ? ["a.txt"] : ["a.txt", "new.txt"]);
        Write(".gitattributes", "a.txt -diff\n");

        await RefreshAsync();
        Assert.Contains("two", Texts);

        await _tab!.RefreshByUserAsync();
        await _ui.WaitForObservedAsync();
        Assert.DoesNotContain("two", Texts);
        Assert.Contains(Texts, text => text.StartsWith("Binary file", StringComparison.Ordinal));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ClosedTabOrAnotherSelection_EndsTheRun(bool close) => UiThread.Run(async () =>
    {
        WriteOneOfEach();
        await SelectAsync("a.txt");
        _git.Clear();
        Write("a.txt", "edited\n");
        _git.Close();
        await _tab!.RefreshStatusAsync();
        await _tab.RefreshStatusAsync();

        if (close)
        {
            _tab.Dispose();
        }
        else
        {
            _tab.SelectChangeRows(false, [], added: null);
        }

        _git.Open();
        await _ui.WaitForObservedAsync();

        Assert.True(_git.Reads.Count <= 1);
        Assert.DoesNotContain("edited", _tab.ChangesDiffLines?.Select(line => line.Text) ?? []);
    });

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!condition())
        {
            await Task.Delay(10, limit.Token);
        }
    }

    private string[] Texts => [.. _tab!.ChangesDiffLines!.Select(line => line.Text)];

    private string Full(string path) => Path.Combine(_repo.RepoPath, path);

    // The time of each write is different and not new, as for a file that was saved before the user looks at it.
    private void Write(string path, string content)
    {
        _repo.WriteFile(path, content);
        _writes++;
        File.SetLastWriteTimeUtc(Full(path), DateTime.UtcNow.AddHours(-1).AddSeconds(_writes));
    }

    private void WriteOneOfEach()
    {
        Write("a.txt", "one\n");
        Write("data.bin", "\0");
        _repo.Commit("Add files");
        Write("a.txt", "two\n");
        Write("data.bin", "\0two");
        Write("new.txt", "new\n");
    }

    private Task SelectManyAsync(int count, bool isStaged = false)
    {
        var paths = Enumerable.Range(0, count).Select(i => $"file{i:00}.txt").ToArray();
        Array.ForEach(paths, path => Write(path, "one\n"));
        _repo.Commit("Add files");
        Array.ForEach(paths, path => Write(path, "two\n"));
        if (isStaged)
        {
            _repo.Run("add", "-A");
        }

        return SelectAsync(paths, isStaged);
    }

    private Task SelectAsync(string path, bool isStaged = false, TempRepo? repo = null) => SelectAsync([path], isStaged, repo);

    private async Task SelectAsync(string[] paths, bool isStaged = false, TempRepo? repo = null)
    {
        repo ??= _repo;
        _tab = await TestTab.OpenAsync(repo, _ui, runner: new GitRunner(repo.Runner.ExecutablePath, _git) { EndGate = _git.WaitAsync });
        await _tab.RefreshStatusAsync();
        // As the list does: a status refresh keeps the selection of the rows.
        var rows = (isStaged ? _tab.StagedRows : _tab.UnstagedRows)!.OfType<ChangeFileRow>()
            .Where(row => paths.Contains(row.File.Path))
            .ToList<ITreeRow>();
        Assert.Equal(paths.Length, rows.Count);
        _tab.SelectChangeRows(isStaged, rows, added: null);
        // The first load starts two processes for each file. That is slow while other tests run.
        await Task.WhenAll(_ui.Observed.Select(observed => observed.Task).ToArray()).WaitAsync(TimeSpan.FromMinutes(2));
        await _ui.WaitForObservedAsync();
    }

    private async Task RefreshAsync()
    {
        await _tab!.RefreshStatusAsync();
        await _ui.WaitForObservedAsync();
    }

    // The git processes that read files. A closed gate keeps their calls from returning.
    private sealed class GitCalls : ICommandLog
    {
        private readonly List<string> _reads = [];

        private TaskCompletionSource? _gate;

        public void Close() => _gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Open() => _gate?.TrySetResult();

        public Task WaitAsync(IReadOnlyList<string> arguments) => IsRead(arguments) ? _gate?.Task ?? Task.CompletedTask : Task.CompletedTask;

        public IReadOnlyList<string> Reads
        {
            get
            {
                lock (_reads)
                {
                    return [.. _reads];
                }
            }
        }

        public void Clear()
        {
            lock (_reads)
            {
                _reads.Clear();
            }
        }

        public void Log(CommandLogEntry entry)
        {
            if (!IsRead(entry.Arguments))
            {
                return;
            }

            lock (_reads)
            {
                _reads.Add(string.Join(' ', entry.Arguments));
            }
        }

        private static bool IsRead(IReadOnlyList<string> arguments) =>
            arguments.Any(argument => argument is "diff" or "ls-files" or "cat-file" or "log");
    }
}
