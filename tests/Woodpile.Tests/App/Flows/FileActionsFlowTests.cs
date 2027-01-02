using System.ComponentModel;
using System.Text;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.App.ViewModels.Flows;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class FileActionsFlowTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
    private readonly TempRepo _repo = new();
    private readonly string _cache = Directory.CreateTempSubdirectory("woodpile-open-cache-").FullName;
    private readonly string _targets = Directory.CreateTempSubdirectory("woodpile-save-target-").FullName;
    private readonly FakeDialogs _dialogs = new();
    private readonly RecordingShell _shell = new();
    private readonly OpenedCopyStore _store;
    private string? _headSha;

    public FileActionsFlowTests()
    {
        _store = new OpenedCopyStore(AppPaths.ForCacheDirectory(_cache));
    }

    public void Dispose()
    {
        TestDirectory.Delete(_cache);
        TestDirectory.Delete(_targets);
        _repo.Dispose();
    }

    [Fact]
    public async Task OpenHistorical_BinaryBytesGoToAUniqueCopyAndShellOpensItAfterTheSave()
    {
        var bytes = new byte[70_000];
        new Random(7).NextBytes(bytes);
        bytes[0] = 0;
        bytes[1] = 0x0D;
        bytes[2] = 0x0A;
        CommitBytes("data/file.bin", bytes, "Binary");
        var snapshot = Snapshot("data/file.bin");
        var statuses = new List<string>();
        var cleanups = new List<DateTimeOffset>();
        var session = await OpenSessionAsync();
        var flow = CreateFlow(statuses: statuses, cleanups: cleanups);

        await flow.OpenHistoricalAsync(session, snapshot, CancellationToken.None);

        var opened = Assert.Single(_shell.OpenedFiles);
        Assert.StartsWith(_store.OpenedRoot, opened, StringComparison.Ordinal);
        Assert.True(File.Exists(opened));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(opened, TestContext.Current.CancellationToken));
        var payloadDirectory = Path.GetDirectoryName(opened)!;
        Assert.Equal(OpenedCopyStore.PayloadFolderName, Path.GetFileName(payloadDirectory));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(payloadDirectory)!, OpenedCopyStore.MetadataName)));
        Assert.Empty(_dialogs.Shown);
        Assert.Single(statuses);
        Assert.Equal(Now, Assert.Single(cleanups));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(_repo.RepoPath, "data", "file.bin"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task OpenHistorical_KeepsCrLfAndLfsPointerBytes()
    {
        CommitBytes("win.txt", "a\r\nb\r\n"u8.ToArray(), "CrLf");
        var pointer = "version https://git-lfs.github.com/spec/v1\noid sha256:abc\nsize 123\n";
        CommitBytes("big.psd", Encoding.UTF8.GetBytes(pointer), "Lfs");
        var session = await OpenSessionAsync();
        var flow = CreateFlow();

        await flow.OpenHistoricalAsync(session, Snapshot("win.txt"), CancellationToken.None);
        await flow.OpenHistoricalAsync(session, Snapshot("big.psd"), CancellationToken.None);

        Assert.Equal(2, _shell.OpenedFiles.Count);
        Assert.Equal("a\r\nb\r\n"u8.ToArray(), await File.ReadAllBytesAsync(_shell.OpenedFiles[0], TestContext.Current.CancellationToken));
        Assert.Equal(pointer, await File.ReadAllTextAsync(_shell.OpenedFiles[1], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task OpenHistorical_PreCancelled_WritesNothingAndStartsNoShell()
    {
        CommitBytes("a.txt", "one"u8.ToArray(), "One");
        var session = await OpenSessionAsync();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await CreateFlow().OpenHistoricalAsync(session, Snapshot("a.txt"), cancellation.Token);

        Assert.Empty(_shell.OpenedFiles);
        Assert.Empty(_dialogs.Shown);
        AssertNoOpenedFolders();
    }

    [Fact]
    public async Task OpenHistorical_CancelDuringRead_RemovesTheCopyAndStartsNoShell()
    {
        CommitBytes("a.txt", "one"u8.ToArray(), "One");
        var runner = new GitRunner(_repo.Runner.ExecutablePath);
        var session = await RepoSession.OpenAsync(runner, _repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.StartGate = gate.Task;
        using var cancellation = new CancellationTokenSource();
        var open = CreateFlow().OpenHistoricalAsync(session, Snapshot("a.txt"), cancellation.Token);
        await WaitForAsync(() => Directory.Exists(_store.OpenedRoot)
            && Directory.EnumerateFiles(_store.OpenedRoot, "*", SearchOption.AllDirectories).Any());
        await cancellation.CancelAsync();
        runner.StartGate = Task.CompletedTask;
        gate.SetResult();
        await open;

        Assert.Empty(_shell.OpenedFiles);
        Assert.Empty(_dialogs.Shown);
        AssertNoOpenedFolders();
    }

    [Fact]
    public async Task OpenHistorical_GitError_ShowsErrorAndLeavesNothing()
    {
        CommitBytes("a.txt", "one"u8.ToArray(), "One");
        var session = await OpenSessionAsync();
        _dialogs.Answer(FakeDialogs.Close);
        var snapshot = Snapshot("a.txt") with { Oid = new string('0', 40) };

        await CreateFlow().OpenHistoricalAsync(session, snapshot, CancellationToken.None);

        Assert.Empty(_shell.OpenedFiles);
        var error = Assert.Single(_dialogs.Shown.OfType<ShownError>());
        Assert.Equal("Open file", error.Title);
        Assert.Equal("Could not open the file. Try again.", error.Message);
        AssertNoOpenedFolders();
    }

    [Fact]
    public async Task OpenHistorical_ShellError_ShowsErrorAndRemovesTheCopy()
    {
        CommitBytes("a.txt", "one"u8.ToArray(), "One");
        var session = await OpenSessionAsync();
        _shell.OpenFileError = new Win32Exception("no shell");
        _dialogs.Answer(FakeDialogs.Close);

        await CreateFlow().OpenHistoricalAsync(session, Snapshot("a.txt"), CancellationToken.None);

        Assert.Empty(_shell.OpenedFiles);
        Assert.Single(_dialogs.Shown.OfType<ShownError>());
        AssertNoOpenedFolders();
    }

    [Theory]
    [InlineData("run.bat")]
    [InlineData("tool.txt")]
    public async Task OpenHistorical_PotentiallyExecutableNeedsConfirmationWithDangerousDefault(string path)
    {
        var bytes = path.EndsWith(".bat", StringComparison.Ordinal)
            ? Encoding.UTF8.GetBytes("echo hi\r\n")
            : Encoding.UTF8.GetBytes("#!/bin/sh\necho hi\n");
        CommitBytes(path, bytes, "Script");
        var session = await OpenSessionAsync();
        var flow = CreateFlow();

        _dialogs.Answer(false);
        await flow.OpenHistoricalAsync(session, Snapshot(path), CancellationToken.None);
        Assert.Empty(_shell.OpenedFiles);
        AssertNoOpenedFolders();
        var question = Assert.Single(_dialogs.Shown.OfType<ConfirmRequest>());
        Assert.True(question.Dangerous);
        Assert.Contains("Only open files you trust", question.Detail!, StringComparison.Ordinal);

        _dialogs.Shown.Clear();
        _dialogs.Answer(true);
        await flow.OpenHistoricalAsync(session, Snapshot(path), CancellationToken.None);
        var opened = Assert.Single(_shell.OpenedFiles);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(opened, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task OpenHistorical_NonDangerousFile_OpensWithoutAConfirmation()
    {
        CommitBytes("notes.txt", "hello"u8.ToArray(), "Notes");
        var session = await OpenSessionAsync();

        await CreateFlow().OpenHistoricalAsync(session, Snapshot("notes.txt"), CancellationToken.None);

        Assert.Single(_shell.OpenedFiles);
        Assert.Empty(_dialogs.Shown);
    }

    [Fact]
    public async Task OpenHistorical_SameBasenameInDifferentFolders_GetsDifferentCopies()
    {
        CommitBytes("a/readme.txt", "A"u8.ToArray(), "A");
        CommitBytes("b/readme.txt", "B"u8.ToArray(), "B");
        var session = await OpenSessionAsync();
        var flow = CreateFlow();

        await flow.OpenHistoricalAsync(session, Snapshot("a/readme.txt"), CancellationToken.None);
        await flow.OpenHistoricalAsync(session, Snapshot("b/readme.txt"), CancellationToken.None);

        Assert.Equal(2, _shell.OpenedFiles.Count);
        Assert.NotEqual(_shell.OpenedFiles[0], _shell.OpenedFiles[1]);
        Assert.NotEqual(Path.GetDirectoryName(_shell.OpenedFiles[0]), Path.GetDirectoryName(_shell.OpenedFiles[1]));
        Assert.Equal("A", await File.ReadAllTextAsync(_shell.OpenedFiles[0], TestContext.Current.CancellationToken));
        Assert.Equal("B", await File.ReadAllTextAsync(_shell.OpenedFiles[1], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task OpenHistorical_LongFileName_IsCappedAndKeepsTheExtension()
    {
        var path = "dir/" + new string('a', 100) + ".txt";
        CommitBytes(path, "long"u8.ToArray(), "Long");
        var session = await OpenSessionAsync();

        await CreateFlow().OpenHistoricalAsync(session, Snapshot(path), CancellationToken.None);

        var opened = Assert.Single(_shell.OpenedFiles);
        var name = Path.GetFileName(opened);
        Assert.True(name.Length <= SafeFileName.MaxLength);
        Assert.EndsWith(".txt", name, StringComparison.Ordinal);
        Assert.Equal("long", await File.ReadAllTextAsync(opened, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task OpenWorking_OpensTheWorkingPath_AndDangerousScriptAsksFirst()
    {
        _repo.WriteFile("run.sh", "echo hi\n");
        _repo.WriteFile("notes.txt", "hello\n");
        var flow = CreateFlow();

        await flow.OpenWorkingAsync(_repo.RepoPath, "notes.txt", CancellationToken.None);
        Assert.Equal([Path.Combine(_repo.RepoPath, "notes.txt")], _shell.OpenedFiles);
        Assert.Empty(_dialogs.Shown);

        _shell.OpenedFiles.Clear();
        _dialogs.Answer(false);
        await flow.OpenWorkingAsync(_repo.RepoPath, "run.sh", CancellationToken.None);
        Assert.Empty(_shell.OpenedFiles);
        Assert.True(Assert.Single(_dialogs.Shown.OfType<ConfirmRequest>()).Dangerous);

        _dialogs.Shown.Clear();
        _dialogs.Answer(true);
        await flow.OpenWorkingAsync(_repo.RepoPath, "run.sh", CancellationToken.None);
        Assert.Equal([Path.Combine(_repo.RepoPath, "run.sh")], _shell.OpenedFiles);
    }

    [Fact]
    public async Task OpenWorking_MissingTraversalAndFolder_StartNoShell()
    {
        Directory.CreateDirectory(Path.Combine(_repo.RepoPath, "dir"));
        var flow = CreateFlow();
        _dialogs.Answer(FakeDialogs.Close);
        _dialogs.Answer(FakeDialogs.Close);
        _dialogs.Answer(FakeDialogs.Close);

        await flow.OpenWorkingAsync(_repo.RepoPath, "missing.txt", CancellationToken.None);
        await flow.OpenWorkingAsync(_repo.RepoPath, "../outside.txt", CancellationToken.None);
        await flow.OpenWorkingAsync(_repo.RepoPath, "dir", CancellationToken.None);

        Assert.Empty(_shell.OpenedFiles);
        Assert.Equal(3, _dialogs.Shown.OfType<ShownError>().Count());
    }

    [Fact]
    public async Task ShowInFolder_OpensTheWorkingFolderOnlyForASafeExistingFile()
    {
        _repo.WriteFile("dir/a.txt", "one\n");
        var flow = CreateFlow();

        await flow.ShowInFolderAsync(_repo.RepoPath, "dir/a.txt", CancellationToken.None);
        Assert.Equal([Path.Combine(_repo.RepoPath, "dir")], _shell.OpenedFolders);

        _shell.OpenedFolders.Clear();
        _dialogs.Answer(FakeDialogs.Close);
        await flow.ShowInFolderAsync(_repo.RepoPath, "missing.txt", CancellationToken.None);
        Assert.Empty(_shell.OpenedFolders);
        Assert.Single(_dialogs.Shown.OfType<ShownError>());
    }

    [Fact]
    public async Task OpenInEditor_OtherCommit_ShowsErrorAndStartsNoShell()
    {
        var first = CommitBytes("a.txt", "one\n"u8.ToArray(), "First");
        CommitBytes("a.txt", "two\n"u8.ToArray(), "Second");
        var session = await OpenSessionAsync();
        _dialogs.Answer(FakeDialogs.Close);
        var snapshot = Snapshot("a.txt", first);

        await CreateFlow().OpenInEditorAsync(session, "code", snapshot, CancellationToken.None);

        Assert.Empty(_shell.EditedFiles);
        var error = Assert.Single(_dialogs.Shown.OfType<ShownError>());
        Assert.Equal("Open in editor (code)", error.Title);
        Assert.Contains("not the current HEAD", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenInEditor_HeadCommit_OpensTheWorkingFileNotTheHistoricalBytes()
    {
        CommitBytes("a.txt", "one\n"u8.ToArray(), "First");
        var head = CommitBytes("a.txt", "two\n"u8.ToArray(), "Second");
        _repo.WriteFile("a.txt", "working\n");
        var session = await OpenSessionAsync();

        await CreateFlow().OpenInEditorAsync(session, "code", Snapshot("a.txt", head), CancellationToken.None);

        var call = Assert.Single(_shell.EditedFiles);
        Assert.Equal("code", call.Command);
        Assert.Equal(Path.Combine(_repo.RepoPath, "a.txt"), call.Path);
        Assert.Equal("working\n", await File.ReadAllTextAsync(call.Path, TestContext.Current.CancellationToken));
        Assert.Empty(_dialogs.Shown);
    }

    [Fact]
    public async Task OpenInEditor_HistoricalAndWorking_CancelledOrClosed_StartsNoShell()
    {
        var head = CommitBytes("a.txt", "one\n"u8.ToArray(), "First");
        var session = await OpenSessionAsync();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var flow = CreateFlow();

        await flow.OpenInEditorAsync(session, "code", Snapshot("a.txt", head), cancellation.Token);
        await flow.OpenInEditorAsync(
            session, "code", RepositoryFileSnapshot.WorkingCopy(_repo.RepoPath, "a.txt"), cancellation.Token);

        Assert.Empty(_shell.EditedFiles);
        Assert.Empty(_dialogs.Shown);
    }

    [Fact]
    public async Task OpenInEditor_HeadChangesDuringTheRead_StartsNoShell()
    {
        var head = CommitBytes("a.txt", "one\n"u8.ToArray(), "First");
        var runner = new GitRunner(_repo.Runner.ExecutablePath);
        var session = await RepoSession.OpenAsync(runner, _repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.StartGate = gate.Task;
        _dialogs.Answer(FakeDialogs.Close);
        var open = CreateFlow().OpenInEditorAsync(session, "code", Snapshot("a.txt", head), CancellationToken.None);
        CommitBytes("a.txt", "two\n"u8.ToArray(), "Second");
        runner.StartGate = Task.CompletedTask;
        gate.SetResult();
        await open;

        Assert.Empty(_shell.EditedFiles);
        Assert.Contains("not the current HEAD", Assert.Single(_dialogs.Shown.OfType<ShownError>()).Message, StringComparison.Ordinal);
    }

    [NeedsTheory(MachineAbility.SymbolicLink)]
    [InlineData(true)]
    public async Task OpenInEditor_PathBecomesALinkDuringTheRead_StartsNoShell(bool _)
    {
        var head = CommitBytes("a.txt", "one\n"u8.ToArray(), "First");
        var outside = Path.Combine(_targets, "outside.txt");
        File.WriteAllText(outside, "outside");
        var runner = new GitRunner(_repo.Runner.ExecutablePath);
        var session = await RepoSession.OpenAsync(runner, _repo.RepoPath);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.StartGate = gate.Task;
        _dialogs.Answer(FakeDialogs.Close);
        var open = CreateFlow().OpenInEditorAsync(session, "code", Snapshot("a.txt", head), CancellationToken.None);
        var working = Path.Combine(_repo.RepoPath, "a.txt");
        File.Delete(working);
        File.CreateSymbolicLink(working, outside);
        runner.StartGate = Task.CompletedTask;
        gate.SetResult();
        await open;

        Assert.Empty(_shell.EditedFiles);
        Assert.Single(_dialogs.Shown.OfType<ShownError>());
    }

    [Fact]
    public async Task OpenInEditor_WorkingCopy_OpensAndRechecksPath()
    {
        _repo.WriteFile("a.txt", "working\n");
        var session = await OpenSessionAsync();

        await CreateFlow().OpenInEditorAsync(
            session, "code", RepositoryFileSnapshot.WorkingCopy(_repo.RepoPath, "a.txt"), CancellationToken.None);

        Assert.Equal([("code", Path.Combine(_repo.RepoPath, "a.txt"))], _shell.EditedFiles);
    }

    [Fact]
    public async Task SaveAs_PreCancelled_StartsNoDialogAndWritesNothing()
    {
        CommitBytes("a.txt", "one"u8.ToArray(), "One");
        var session = await OpenSessionAsync();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await CreateFlow().SaveAsAsync(session, Snapshot("a.txt"), cancellation.Token);

        Assert.Empty(_dialogs.Shown);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_targets));
    }

    [Fact]
    public async Task SaveAs_PickerCancel_WritesNothing()
    {
        CommitBytes("a.txt", "one"u8.ToArray(), "One");
        var session = await OpenSessionAsync();
        _dialogs.Answer(null);

        await CreateFlow().SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);

        Assert.Empty(Directory.EnumerateFileSystemEntries(_targets));
        var picker = Assert.Single(_dialogs.Shown.OfType<SaveFileDialogRequest>());
        Assert.Equal("a.txt", picker.SuggestedFileName);
        Assert.Empty(_shell.OpenedFiles);
    }

    [Fact]
    public async Task SaveAs_ExactBytesArePublishedAndSuccessIsReported()
    {
        var bytes = new byte[300_000];
        new Random(11).NextBytes(bytes);
        bytes[0] = 0x0D;
        bytes[1] = 0x0A;
        CommitBytes("data.bin", bytes, "Data");
        CommitBytes("win.txt", "x\r\ny\r\n"u8.ToArray(), "CrLf");
        var pointer = "version https://git-lfs.github.com/spec/v1\noid sha256:abc\nsize 5\n";
        CommitBytes("big.psd", Encoding.UTF8.GetBytes(pointer), "Lfs");
        var session = await OpenSessionAsync();
        var statuses = new List<string>();
        var flow = CreateFlow(statuses: statuses);
        var binaryTarget = Path.Combine(_targets, "data-copy.bin");
        var textTarget = Path.Combine(_targets, "win-copy.txt");
        var lfsTarget = Path.Combine(_targets, "big-copy.psd");
        _dialogs.Answer(binaryTarget);
        _dialogs.Answer(textTarget);
        _dialogs.Answer(lfsTarget);

        await flow.SaveAsAsync(session, Snapshot("data.bin", suggested: "data.bin"), CancellationToken.None);
        await flow.SaveAsAsync(session, Snapshot("win.txt", suggested: "win.txt"), CancellationToken.None);
        await flow.SaveAsAsync(session, Snapshot("big.psd", suggested: "big.psd"), CancellationToken.None);

        Assert.Equal(bytes, await File.ReadAllBytesAsync(binaryTarget, TestContext.Current.CancellationToken));
        Assert.Equal("x\r\ny\r\n"u8.ToArray(), await File.ReadAllBytesAsync(textTarget, TestContext.Current.CancellationToken));
        Assert.Equal(pointer, await File.ReadAllTextAsync(lfsTarget, TestContext.Current.CancellationToken));
        Assert.Equal(3, statuses.Count);
        Assert.All(statuses, status => Assert.StartsWith("Saved ", status, StringComparison.Ordinal));
        Assert.Empty(Directory.EnumerateFiles(_targets, "*.tmp"));
        Assert.Empty(_dialogs.Shown.OfType<ConfirmRequest>());
    }

    [Fact]
    public async Task SaveAs_SuggestedNameIsSafe()
    {
        var path = "dir/" + new string('b', 100) + ".txt";
        CommitBytes(path, "one"u8.ToArray(), "One");
        var session = await OpenSessionAsync();
        _dialogs.Answer(null);

        await CreateFlow().SaveAsAsync(session, Snapshot(path, suggested: path), CancellationToken.None);

        var picker = Assert.Single(_dialogs.Shown.OfType<SaveFileDialogRequest>());
        Assert.True(picker.SuggestedFileName.Length <= SafeFileName.MaxLength);
        Assert.EndsWith(".txt", picker.SuggestedFileName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveAs_ExistingTarget_CancelKeepsTheOldFileAndConfirmReplacesIt()
    {
        CommitBytes("a.txt", "new"u8.ToArray(), "One");
        var target = Path.Combine(_targets, "report.txt");
        File.WriteAllText(target, "old");
        var session = await OpenSessionAsync();
        var flow = CreateFlow();

        _dialogs.Answer(target);
        _dialogs.Answer(false);
        await flow.SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);
        Assert.Equal("old", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
        var question = Assert.Single(_dialogs.Shown.OfType<ConfirmRequest>());
        Assert.True(question.Dangerous);
        Assert.Contains(target, question.Question, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(_targets, "*.tmp"));

        _dialogs.Shown.Clear();
        _dialogs.Answer(target);
        _dialogs.Answer(true);
        await flow.SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);
        Assert.Equal("new", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
        Assert.Empty(Directory.EnumerateFiles(_targets, "*.tmp"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveAs_TargetAppearsBeforePublish_IsNotOverwrittenWithoutANewQuestion(bool confirm)
    {
        CommitBytes("a.txt", "blob"u8.ToArray(), "One");
        var target = Path.Combine(_targets, "appeared.txt");
        var session = await OpenSessionAsync();
        var statuses = new List<string>();
        var flow = CreateFlow(
            beforePublish: (_, _) =>
            {
                File.WriteAllText(target, "appeared");
                return Task.CompletedTask;
            },
            statuses: statuses);
        _dialogs.Answer(target);
        _dialogs.Answer(confirm);

        await flow.SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);

        var question = Assert.Single(_dialogs.Shown.OfType<ConfirmRequest>());
        Assert.True(question.Dangerous);
        Assert.Contains(target, question.Question, StringComparison.Ordinal);
        Assert.Equal(confirm ? "blob" : "appeared", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
        Assert.Equal(confirm, statuses.Count == 1);
        Assert.Empty(Directory.EnumerateFiles(_targets, "*.tmp"));
    }

    [Fact]
    public async Task SaveAs_ConfirmedTargetChangesBeforePublish_FailsWithoutOverwrite()
    {
        CommitBytes("a.txt", "blob"u8.ToArray(), "One");
        var target = Path.Combine(_targets, "changed.txt");
        File.WriteAllText(target, "old");
        var session = await OpenSessionAsync();
        var flow = CreateFlow(beforePublish: (_, _) =>
        {
            File.WriteAllText(target, "changed by someone else");
            return Task.CompletedTask;
        });
        _dialogs.Answer(target);
        _dialogs.Answer(true);
        _dialogs.Answer(FakeDialogs.Close);

        await flow.SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);

        Assert.Equal("changed by someone else", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
        var error = Assert.Single(_dialogs.Shown.OfType<ShownError>());
        Assert.Contains("changed while saving", error.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(_targets, "*.tmp"));
    }

    [Fact]
    public async Task SaveAs_ConfirmedTargetBecomesADirectory_FailsWithoutOverwrite()
    {
        CommitBytes("a.txt", "blob"u8.ToArray(), "One");
        var target = Path.Combine(_targets, "becomes-dir");
        File.WriteAllText(target, "old");
        var session = await OpenSessionAsync();
        var flow = CreateFlow(beforePublish: (_, _) =>
        {
            File.Delete(target);
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "inside.txt"), "inside");
            return Task.CompletedTask;
        });
        _dialogs.Answer(target);
        _dialogs.Answer(true);
        _dialogs.Answer(FakeDialogs.Close);

        await flow.SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);

        Assert.True(Directory.Exists(target));
        Assert.Equal("inside", await File.ReadAllTextAsync(Path.Combine(target, "inside.txt"), TestContext.Current.CancellationToken));
        Assert.Single(_dialogs.Shown.OfType<ShownError>());
        Assert.Empty(Directory.EnumerateFiles(_targets, "*.tmp"));
    }

    [Fact]
    public async Task SaveAs_NewTargetBecomesADirectory_FailsWithoutConfirm()
    {
        CommitBytes("a.txt", "blob"u8.ToArray(), "One");
        var target = Path.Combine(_targets, "new-dir");
        var session = await OpenSessionAsync();
        var flow = CreateFlow(beforePublish: (_, _) =>
        {
            Directory.CreateDirectory(target);
            return Task.CompletedTask;
        });
        _dialogs.Answer(target);
        _dialogs.Answer(FakeDialogs.Close);

        await flow.SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);

        Assert.True(Directory.Exists(target));
        Assert.Single(_dialogs.Shown.OfType<ShownError>());
        Assert.Empty(Directory.EnumerateFiles(_targets, "*.tmp"));
    }

    [NeedsTheory(MachineAbility.SymbolicLink)]
    [InlineData(true)]
    public async Task SaveAs_ConfirmedTargetBecomesASymbolicLink_FailsWithoutOverwrite(bool _)
    {
        CommitBytes("a.txt", "blob"u8.ToArray(), "One");
        var target = Path.Combine(_targets, "becomes-link");
        var outside = Path.Combine(_targets, "outside.txt");
        File.WriteAllText(target, "old");
        File.WriteAllText(outside, "outside");
        var session = await OpenSessionAsync();
        var flow = CreateFlow(beforePublish: (_, _) =>
        {
            File.Delete(target);
            File.CreateSymbolicLink(target, outside);
            return Task.CompletedTask;
        });
        _dialogs.Answer(target);
        _dialogs.Answer(true);
        _dialogs.Answer(FakeDialogs.Close);

        await flow.SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);

        Assert.Equal("outside", await File.ReadAllTextAsync(outside));
        Assert.Single(_dialogs.Shown.OfType<ShownError>());
        Assert.Empty(Directory.EnumerateFiles(_targets, "*.tmp"));
    }

    [NeedsTheory(MachineAbility.SymbolicLink)]
    [InlineData(true)]
    public async Task SaveAs_TargetThatIsAlreadyALink_IsRejected(bool _)
    {
        CommitBytes("a.txt", "blob"u8.ToArray(), "One");
        var target = Path.Combine(_targets, "link.txt");
        var outside = Path.Combine(_targets, "outside.txt");
        File.WriteAllText(outside, "outside");
        File.CreateSymbolicLink(target, outside);
        var session = await OpenSessionAsync();
        _dialogs.Answer(target);
        _dialogs.Answer(FakeDialogs.Close);

        await CreateFlow().SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);

        Assert.Equal("outside", await File.ReadAllTextAsync(outside));
        Assert.Single(_dialogs.Shown.OfType<ShownError>());
        Assert.Empty(_dialogs.Shown.OfType<ConfirmRequest>());
        Assert.Empty(Directory.EnumerateFiles(_targets, "*.tmp"));
    }

    [Fact]
    public async Task SaveAs_TargetDirectoryMissingFolderAndBadName_AreRejectedBeforeAnyWrite()
    {
        CommitBytes("a.txt", "blob"u8.ToArray(), "One");
        var directory = Path.Combine(_targets, "folder");
        Directory.CreateDirectory(directory);
        var missing = Path.Combine(_targets, "missing", "out.txt");
        var session = await OpenSessionAsync();
        var flow = CreateFlow();
        _dialogs.Answer(directory);
        _dialogs.Answer(FakeDialogs.Close);
        _dialogs.Answer(missing);
        _dialogs.Answer(FakeDialogs.Close);

        await flow.SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);
        await flow.SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);

        Assert.Equal(2, _dialogs.Shown.OfType<ShownError>().Count());
        Assert.Empty(_dialogs.Shown.OfType<ConfirmRequest>());
        Assert.False(File.Exists(missing));
        Assert.True(Directory.Exists(directory));
        Assert.Empty(Directory.EnumerateFiles(_targets, "*.tmp"));
    }

    [Fact]
    public async Task SaveAs_CancelDuringRead_KeepsOldTargetAndRemovesTemp()
    {
        CommitBytes("a.txt", "blob"u8.ToArray(), "One");
        var target = Path.Combine(_targets, "cancel-read.txt");
        File.WriteAllText(target, "old");
        var runner = new GitRunner(_repo.Runner.ExecutablePath);
        var session = await RepoSession.OpenAsync(runner, _repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.StartGate = gate.Task;
        using var cancellation = new CancellationTokenSource();
        _dialogs.Answer(target);
        _dialogs.Answer(true);
        var save = CreateFlow().SaveAsAsync(session, Snapshot("a.txt"), cancellation.Token);
        await WaitForAsync(() => Directory.EnumerateFiles(_targets, ".wp-*.tmp").Any());
        await cancellation.CancelAsync();
        runner.StartGate = Task.CompletedTask;
        gate.SetResult();
        await save;

        Assert.Equal("old", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
        Assert.Empty(Directory.EnumerateFiles(_targets, ".wp-*.tmp"));
        Assert.Empty(_dialogs.Shown.OfType<ShownError>());
    }

    [Fact]
    public async Task SaveAs_CancelBeforeMove_KeepsOldTargetAndRemovesTemp()
    {
        CommitBytes("a.txt", "blob"u8.ToArray(), "One");
        var target = Path.Combine(_targets, "cancel-move.txt");
        File.WriteAllText(target, "old");
        var session = await OpenSessionAsync();
        using var cancellation = new CancellationTokenSource();
        var flow = CreateFlow(beforePublish: (_, _) =>
        {
            cancellation.Cancel();
            return Task.CompletedTask;
        });
        _dialogs.Answer(target);
        _dialogs.Answer(true);

        await flow.SaveAsAsync(session, Snapshot("a.txt"), cancellation.Token);

        Assert.Equal("old", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
        Assert.Empty(Directory.EnumerateFiles(_targets, ".wp-*.tmp"));
        Assert.Empty(_dialogs.Shown.OfType<ShownError>());
    }

    [Fact]
    public async Task SaveAs_GitError_KeepsOldTargetAndRemovesTemp()
    {
        CommitBytes("a.txt", "blob"u8.ToArray(), "One");
        var target = Path.Combine(_targets, "git-error.txt");
        File.WriteAllText(target, "old");
        var session = await OpenSessionAsync();
        _dialogs.Answer(target);
        _dialogs.Answer(true);
        _dialogs.Answer(FakeDialogs.Close);
        var snapshot = Snapshot("a.txt") with { Oid = new string('0', 40) };

        await CreateFlow().SaveAsAsync(session, snapshot, CancellationToken.None);

        Assert.Equal("old", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
        Assert.Single(_dialogs.Shown.OfType<ShownError>());
        Assert.Empty(Directory.EnumerateFiles(_targets, ".wp-*.tmp"));
    }

    [Fact]
    public async Task SaveAs_InvalidTargetName_ShowsErrorWithoutWriting()
    {
        CommitBytes("a.txt", "blob"u8.ToArray(), "One");
        var target = Path.Combine(_targets, new string('x', 300) + ".txt");
        var session = await OpenSessionAsync();
        _dialogs.Answer(target);
        _dialogs.Answer(FakeDialogs.Close);

        await CreateFlow().SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);

        Assert.Single(_dialogs.Shown.OfType<ShownError>());
        Assert.False(File.Exists(target));
        Assert.Empty(Directory.EnumerateFiles(_targets, ".wp-*.tmp"));
    }

    [NeedsTheory(MachineAbility.DenyNewFile)]
    [InlineData("denied")]
    public async Task SaveAs_AccessDenied_ShowsErrorAndLeavesNoTemp(string _)
    {
        CommitBytes("a.txt", "blob"u8.ToArray(), "One");
        var folder = Path.Combine(_targets, "denied");
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, "out.txt");
        var session = await OpenSessionAsync();
        _dialogs.Answer(target);
        _dialogs.Answer(FakeDialogs.Close);
        FolderAccess.DenyCreate(folder);
        try
        {
            await CreateFlow().SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);

            Assert.False(File.Exists(target));
            Assert.Single(_dialogs.Shown.OfType<ShownError>());
            Assert.Empty(Directory.EnumerateFiles(folder));
        }
        finally
        {
            FolderAccess.Reset(folder);
        }
    }

    [Fact]
    public async Task OpenInEditor_SubmoduleAndMissingPath_StartNoShell()
    {
        CommitBytes("a.txt", "one\n"u8.ToArray(), "One");
        var session = await OpenSessionAsync();
        _dialogs.Answer(FakeDialogs.Close);
        _dialogs.Answer(FakeDialogs.Close);
        var head = _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var missing = new RepositoryFileSnapshot(
            _repo.RepoPath, head, new string('b', 40), "missing.txt", null, TreeEntryKind.Blob);
        var submodule = new RepositoryFileSnapshot(_repo.RepoPath, head, new string('a', 40), "sub", null, TreeEntryKind.Submodule);
        var flow = CreateFlow();

        await flow.OpenInEditorAsync(session, "code", missing, CancellationToken.None);
        await flow.OpenInEditorAsync(session, "code", submodule, CancellationToken.None);

        Assert.Empty(_shell.EditedFiles);
        Assert.Equal(2, _dialogs.Shown.OfType<ShownError>().Count());
    }

    [Fact]
    public async Task SaveAs_TargetAppearsBeforeMove_ReplacedWhileConfirmOpen_IsNotOverwritten()
    {
        CommitBytes("a.txt", "blob"u8.ToArray(), "One");
        var target = Path.Combine(_targets, "race.txt");
        var session = await OpenSessionAsync();
        var firstMove = true;
        var flow = CreateFlow(beforeMove: (_, _) =>
        {
            if (firstMove)
            {
                firstMove = false;
                File.WriteAllText(target, "appeared");
            }

            return Task.CompletedTask;
        });
        _dialogs.Answer(target);
        _dialogs.Answer(true, () => File.WriteAllText(target, "replaced while dialog open"));
        _dialogs.Answer(FakeDialogs.Close);

        await flow.SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);

        Assert.Equal("replaced while dialog open", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
        Assert.Single(_dialogs.Shown.OfType<ConfirmRequest>());
        Assert.Contains("changed while saving", Assert.Single(_dialogs.Shown.OfType<ShownError>()).Message, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(_targets, ".wp-*.tmp"));
    }

    [Fact]
    public async Task SaveAs_TargetContentChangesWithSameLengthAndTime_IsNotOverwritten()
    {
        CommitBytes("a.txt", "blob"u8.ToArray(), "One");
        var target = Path.Combine(_targets, "same-shape.txt");
        File.WriteAllText(target, "abcd");
        var originalLastWrite = File.GetLastWriteTimeUtc(target);
        var session = await OpenSessionAsync();
        var flow = CreateFlow(beforePublish: (_, _) =>
        {
            File.WriteAllText(target, "wxyz");
            File.SetLastWriteTimeUtc(target, originalLastWrite);
            return Task.CompletedTask;
        });
        _dialogs.Answer(target);
        _dialogs.Answer(true);
        _dialogs.Answer(FakeDialogs.Close);

        await flow.SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);

        Assert.Equal("wxyz", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
        Assert.Contains("changed while saving", Assert.Single(_dialogs.Shown.OfType<ShownError>()).Message, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(_targets, ".wp-*.tmp"));
    }

    [NeedsTheory(MachineAbility.SymbolicLink)]
    [InlineData("link")]
    public async Task SaveAs_AncestorBecomesALinkDuringConfirm_StagesNothing(string _)
    {
        CommitBytes("a.txt", "blob"u8.ToArray(), "One");
        var real = Path.Combine(_targets, "real");
        var moved = Path.Combine(_targets, "moved");
        var outside = Path.Combine(_targets, "outside");
        Directory.CreateDirectory(real);
        Directory.CreateDirectory(outside);
        var target = Path.Combine(real, "out.txt");
        File.WriteAllText(target, "old");
        var session = await OpenSessionAsync();
        var flow = CreateFlow();
        _dialogs.Answer(target);
        _dialogs.Answer(true, () =>
        {
            Directory.Move(real, moved);
            Directory.CreateSymbolicLink(real, outside);
        });
        _dialogs.Answer(FakeDialogs.Close);

        await flow.SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);

        Assert.Equal("old", await File.ReadAllTextAsync(Path.Combine(moved, "out.txt")));
        Assert.Empty(Directory.GetFileSystemEntries(outside));
        Assert.True(Directory.GetFiles(moved, ".wp-*.tmp").Length == 0);
        Assert.Single(_dialogs.Shown.OfType<ShownError>());
    }

    [NeedsTheory(MachineAbility.SymbolicLink)]
    [InlineData("link")]
    public async Task SaveAs_AncestorBecomesALinkBeforePublish_DoesNotDeleteThroughTheLink(string _)
    {
        CommitBytes("a.txt", "blob"u8.ToArray(), "One");
        var real = Path.Combine(_targets, "real");
        var moved = Path.Combine(_targets, "moved");
        var outside = Path.Combine(_targets, "outside");
        Directory.CreateDirectory(real);
        Directory.CreateDirectory(outside);
        var target = Path.Combine(real, "out.txt");
        var session = await OpenSessionAsync();
        var outsideNames = new List<string>();
        var flow = CreateFlow(beforePublish: (stagingPath, _) =>
        {
            var name = Path.GetFileName(stagingPath);
            outsideNames.Add(name);
            File.WriteAllText(Path.Combine(outside, name), "keep");
            Directory.Move(real, moved);
            Directory.CreateSymbolicLink(real, outside);
            return Task.CompletedTask;
        });
        _dialogs.Answer(target);
        _dialogs.Answer(FakeDialogs.Close);

        await flow.SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);

        var name = Assert.Single(outsideNames);
        Assert.Equal("keep", await File.ReadAllTextAsync(Path.Combine(outside, name)));
        Assert.False(File.Exists(Path.Combine(outside, "out.txt")));
        Assert.Single(_dialogs.Shown.OfType<ShownError>());
    }

    [Fact]
    public async Task OpenHistorical_FileNamedLikeMetadata_IsOpenedFromThePayloadFolder()
    {
        const string name = OpenedCopyStore.MetadataName;
        CommitBytes(name, "blob-data"u8.ToArray(), "Meta name");
        var session = await OpenSessionAsync();

        await CreateFlow().OpenHistoricalAsync(session, Snapshot(name), CancellationToken.None);

        var opened = Assert.Single(_shell.OpenedFiles);
        Assert.Equal("blob-data", await File.ReadAllTextAsync(opened, TestContext.Current.CancellationToken));
        Assert.Equal(OpenedCopyStore.MetadataName, Path.GetFileName(opened));
        Assert.Equal(OpenedCopyStore.PayloadFolderName, Path.GetFileName(Path.GetDirectoryName(opened)));
        var folder = Path.GetDirectoryName(Path.GetDirectoryName(opened))!;
        var metadata = await File.ReadAllTextAsync(Path.Combine(folder, OpenedCopyStore.MetadataName), TestContext.Current.CancellationToken);
        Assert.Contains("version=3", metadata, StringComparison.Ordinal);
        Assert.DoesNotContain("blob-data", metadata, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenHistorical_GitExecutableMode_AsksEvenForPlainText()
    {
        _repo.WriteFile("plain.txt", "no shebang\n");
        _repo.Run("add", "--", "plain.txt");
        _repo.Run("update-index", "--chmod=+x", "--", "plain.txt");
        _repo.Run("commit", "--quiet", "-m", "Exec");
        _headSha = null;
        var snapshot = Snapshot("plain.txt");
        Assert.Equal("100755", snapshot.Mode);
        var session = await OpenSessionAsync();
        var flow = CreateFlow();

        _dialogs.Answer(false);
        await flow.OpenHistoricalAsync(session, snapshot, CancellationToken.None);
        Assert.Empty(_shell.OpenedFiles);
        Assert.True(Assert.Single(_dialogs.Shown.OfType<ConfirmRequest>()).Dangerous);

        _dialogs.Shown.Clear();
        _dialogs.Answer(true);
        await flow.OpenHistoricalAsync(session, snapshot, CancellationToken.None);
        Assert.Single(_shell.OpenedFiles);
    }

    [Fact]
    public async Task OpenHistorical_CancelAfterUnrelatedFileAppears_DeletesOnlyTheCreatedFiles()
    {
        CommitBytes("run.bat", "echo hi"u8.ToArray(), "Script");
        var session = await OpenSessionAsync();
        var flow = CreateFlow();
        _dialogs.Answer(false, () =>
        {
            var folder = Directory.GetDirectories(_store.OpenedRoot).Single();
            File.WriteAllText(Path.Combine(folder, "unrelated.txt"), "keep");
            File.WriteAllText(Path.Combine(folder, OpenedCopyStore.PayloadFolderName, "unrelated-payload.txt"), "keep-payload");
        });

        await flow.OpenHistoricalAsync(session, Snapshot("run.bat"), CancellationToken.None);

        Assert.Empty(_shell.OpenedFiles);
        var onlyFolder = Directory.GetDirectories(_store.OpenedRoot).Single();
        Assert.Equal("keep", await File.ReadAllTextAsync(Path.Combine(onlyFolder, "unrelated.txt"), TestContext.Current.CancellationToken));
        Assert.Equal(
            "keep-payload",
            await File.ReadAllTextAsync(Path.Combine(onlyFolder, OpenedCopyStore.PayloadFolderName, "unrelated-payload.txt"), TestContext.Current.CancellationToken));
        Assert.False(File.Exists(Path.Combine(onlyFolder, OpenedCopyStore.MetadataName)));
        Assert.False(File.Exists(Path.Combine(onlyFolder, OpenedCopyStore.PayloadFolderName, "run.bat")));
    }

    [Fact]
    public async Task OpenHistorical_LaunchedCopyOverQuotaIsProtectedByGracePeriod()
    {
        CommitBytes("large.txt", "this is larger than the test quota"u8.ToArray(), "Large");
        var now = Now;
        var store = new OpenedCopyStore(
            _cache, maxBytes: 4, clock: () => now, launchGrace: TimeSpan.FromMinutes(10));
        var flow = new FileActionsFlow(_dialogs, _shell, store, () => now, null, null, null, _ => { });
        var session = await OpenSessionAsync();

        await flow.OpenHistoricalAsync(session, Snapshot("large.txt"), CancellationToken.None);

        var opened = Assert.Single(_shell.OpenedFiles);
        Assert.True(File.Exists(opened));
        Assert.Equal(0, store.Cleanup(now));
        Assert.True(File.Exists(opened));
        now += TimeSpan.FromMinutes(11);
        Assert.Equal(1, store.Cleanup(now));
        Assert.False(File.Exists(opened));
    }

    [Fact]
    public async Task SaveAs_TargetSwappedBeforeFinalPublish_IsNotOverwritten()
    {
        CommitBytes("a.txt", "blob"u8.ToArray(), "One");
        var target = Path.Combine(_targets, "swap.txt");
        File.WriteAllText(target, "old");
        var session = await OpenSessionAsync();
        var flow = CreateFlow(beforeMove: (_, _) =>
        {
            File.Delete(target);
            File.WriteAllText(target, "new file");
            return Task.CompletedTask;
        });
        _dialogs.Answer(target);
        _dialogs.Answer(true);
        _dialogs.Answer(FakeDialogs.Close);

        await flow.SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);

        Assert.Equal("new file", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
        Assert.Contains("changed while saving", Assert.Single(_dialogs.Shown.OfType<ShownError>()).Message, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(_targets, ".wp-*.tmp"));
    }

    [NeedsTheory(MachineAbility.SymbolicLink)]
    [InlineData("link")]
    public async Task SaveAs_AncestorSwapBeforeFinalPublish_IsBlockedOrDetectedWithoutOverwrite(string _)
    {
        CommitBytes("a.txt", "blob"u8.ToArray(), "One");
        var real = Path.Combine(_targets, "real");
        var moved = Path.Combine(_targets, "moved");
        var outside = Path.Combine(_targets, "outside");
        Directory.CreateDirectory(real);
        Directory.CreateDirectory(outside);
        var target = Path.Combine(real, "out.txt");
        File.WriteAllText(target, "old");
        var session = await OpenSessionAsync();
        var renameBlocked = false;
        var flow = CreateFlow(beforeMove: (_, _) =>
        {
            try
            {
                Directory.Move(real, moved);
                Directory.CreateSymbolicLink(real, outside);
            }
            catch (IOException)
            {
                renameBlocked = true;
            }

            return Task.CompletedTask;
        });
        _dialogs.Answer(target);
        _dialogs.Answer(true);
        _dialogs.Answer(FakeDialogs.Close);

        await flow.SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);

        Assert.Empty(Directory.GetFileSystemEntries(outside));
        if (renameBlocked)
        {
            Assert.Equal("blob", await File.ReadAllTextAsync(target));
        }
        else
        {
            Assert.Equal("old", await File.ReadAllTextAsync(Path.Combine(moved, "out.txt")));
            Assert.Single(_dialogs.Shown.OfType<ShownError>());
        }
    }

    [Fact]
    public async Task SaveAs_ReplacedStagingFile_IsNeitherPublishedNorDeleted()
    {
        CommitBytes("a.txt", "blob"u8.ToArray(), "One");
        var target = Path.Combine(_targets, "staging-swap.txt");
        var session = await OpenSessionAsync();
        string? stagingPath = null;
        var flow = CreateFlow(beforeMove: (path, _) =>
        {
            if (stagingPath is null)
            {
                stagingPath = path;
                File.Delete(path);
                File.WriteAllText(path, "replacement");
            }

            return Task.CompletedTask;
        });
        _dialogs.Answer(target);
        _dialogs.Answer(FakeDialogs.Close);

        await flow.SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);

        Assert.NotNull(stagingPath);
        Assert.Equal("replacement", await File.ReadAllTextAsync(stagingPath!, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(target));
        Assert.Contains("saved copy changed", Assert.Single(_dialogs.Shown.OfType<ShownError>()).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenHistorical_LaunchSubstitution_StartsNoShellAndKeepsReplacement()
    {
        CommitBytes("run.bat", "echo hi"u8.ToArray(), "Script");
        var session = await OpenSessionAsync();
        string? replacementPath = null;
        var flow = CreateFlow();
        _dialogs.Answer(true, () =>
        {
            var payload = Directory.EnumerateFiles(_store.OpenedRoot, "run.bat", SearchOption.AllDirectories).Single();
            File.Delete(payload);
            File.WriteAllText(payload, "replacement");
            replacementPath = payload;
        });
        _dialogs.Answer(FakeDialogs.Close);

        await flow.OpenHistoricalAsync(session, Snapshot("run.bat"), CancellationToken.None);

        Assert.Empty(_shell.OpenedFiles);
        Assert.NotNull(replacementPath);
        Assert.Equal("replacement", await File.ReadAllTextAsync(replacementPath!, TestContext.Current.CancellationToken));
        Assert.Contains("changed before it could be opened", Assert.Single(_dialogs.Shown.OfType<ShownError>()).Message, StringComparison.Ordinal);
    }

    [NeedsTheory(MachineAbility.SymbolicLink)]
    [InlineData("link")]
    public async Task OpenHistorical_RedirectedCacheRoot_StartsNoShellAndWritesNothing(string _)
    {
        CommitBytes("a.txt", "one"u8.ToArray(), "One");
        var outside = Directory.CreateTempSubdirectory("woodpile-cache-outside-").FullName;
        try
        {
            var linkRoot = Path.Combine(_targets, "cache-link");
            Directory.CreateSymbolicLink(linkRoot, outside);
            var store = new OpenedCopyStore(Path.Combine(linkRoot, "cache"));
            var flow = new FileActionsFlow(_dialogs, _shell, store, () => Now, null, null, null, _ => { });
            var session = await OpenSessionAsync();
            _dialogs.Answer(FakeDialogs.Close);

            await flow.OpenHistoricalAsync(session, Snapshot("a.txt"), CancellationToken.None);

            Assert.Empty(_shell.OpenedFiles);
            Assert.Single(_dialogs.Shown.OfType<ShownError>());
            Assert.False(Directory.Exists(Path.Combine(outside, "cache")));
        }
        finally
        {
            TestDirectory.Delete(outside);
        }
    }

    [Fact]
    public async Task SharedStore_ProtectsLaunchedCopiesAcrossTwoFlows()
    {
        CommitBytes("a.txt", "aaaaaaaaaa"u8.ToArray(), "A");
        CommitBytes("b.txt", "bbbbbbbbbb"u8.ToArray(), "B");
        var now = Now;
        var store = new OpenedCopyStore(
            _cache, maxBytes: 4, clock: () => now, launchGrace: TimeSpan.FromMinutes(10));
        var flowA = new FileActionsFlow(_dialogs, _shell, store, () => now, null, null, null, _ => { });
        var flowB = new FileActionsFlow(_dialogs, _shell, store, () => now, null, null, null, _ => { });
        var session = await OpenSessionAsync();

        await flowA.OpenHistoricalAsync(session, Snapshot("a.txt"), CancellationToken.None);
        var first = Assert.Single(_shell.OpenedFiles);
        await flowB.OpenHistoricalAsync(session, Snapshot("b.txt"), CancellationToken.None);
        var second = _shell.OpenedFiles[1];

        Assert.Equal(0, store.Cleanup(now));
        Assert.True(File.Exists(first));
        Assert.True(File.Exists(second));

        now += TimeSpan.FromMinutes(11);
        Assert.True(store.Cleanup(now) >= 1);
        Assert.False(File.Exists(first));
    }

    [Fact]
    public async Task SaveAs_LongUnicodeTargetName_UsesShortStagingName()
    {
        CommitBytes("a.txt", "blob"u8.ToArray(), "One");
        var longName = new string('文', 80) + ".txt";
        var target = Path.Combine(_targets, longName);
        var statuses = new List<string>();
        var session = await OpenSessionAsync();
        _dialogs.Answer(target);

        await CreateFlow(statuses: statuses).SaveAsAsync(session, Snapshot("a.txt"), CancellationToken.None);

        Assert.Equal("blob", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
        Assert.Single(statuses);
        Assert.Empty(Directory.EnumerateFiles(_targets, ".wp-*.tmp"));
    }

    private FileActionsFlow CreateFlow(
        Func<string, CancellationToken, Task>? beforePublish = null,
        List<string>? statuses = null,
        List<DateTimeOffset>? cleanups = null,
        Func<string, CancellationToken, Task>? beforeMove = null,
        Action<string, Exception>? logCritical = null) =>
        new(
            _dialogs,
            _shell,
            _store,
            () => Now,
            logCritical,
            statuses is null ? null : statuses.Add,
            beforePublish,
            cleanups is null ? null : cleanups.Add,
            beforeMove);

    private async Task<RepoSession> OpenSessionAsync() => await RepoSession.OpenAsync(_repo.Runner, _repo.RepoPath);

    private string CommitBytes(string path, byte[] bytes, string message)
    {
        var fullPath = Path.Combine(_repo.RepoPath, path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllBytes(fullPath, bytes);
        _repo.Commit(message);
        _headSha = _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        return _headSha;
    }

    private RepositoryFileSnapshot Snapshot(string path, string? commitSha = null, string? suggested = null)
    {
        var sha = commitSha ?? _headSha ?? _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var tree = _repo.Run("ls-tree", sha, "--", path).StandardOutput.Trim();
        var fields = tree.Length > 0 ? tree.Split('\t')[0].Split(' ') : [];
        var oid = fields.Length >= 3 ? fields[2] : _repo.Run("rev-parse", $"{sha}:{path}").StandardOutput.Trim();
        var mode = fields.Length >= 3 ? fields[0] : null;
        _ = suggested;
        return new RepositoryFileSnapshot(_repo.RepoPath, sha, oid, path, null, TreeEntryKind.Blob, Mode: mode);
    }

    private void AssertNoOpenedFolders() =>
        Assert.False(Directory.Exists(_store.OpenedRoot) && Directory.EnumerateFileSystemEntries(_store.OpenedRoot).Any());

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(5))
            {
                Assert.Fail("Condition was not true in time.");
            }

            await Task.Delay(10);
        }
    }
}
