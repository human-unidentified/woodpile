using System.ComponentModel;
using System.Runtime.CompilerServices;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Running;
using Woodpile.Tests.App.Fakes;

namespace Woodpile.Tests.App;

public sealed class BranchCompareViewModelTests
{
    private const string CurrentSha = "1111111111111111111111111111111111111111";
    private const string SelectedSha = "2222222222222222222222222222222222222222";
    private const string MergeBaseSha = "3333333333333333333333333333333333333333";
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset CommitDate = new(2026, 1, 2, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public Task Load_ShowsTheFilesThatWouldConflictAndForgetsThemWhenTheNextReadFails() => UiThread.Run(async () =>
    {
        var fails = false;
        (string, string)? asked = null;
        var vm = Create(
            new InlineUiDispatcher(),
            conflicts: (current, selected, _) =>
            {
                asked = (current, selected);
                return fails
                    ? Task.FromException<ConflictPreview?>(new InvalidOperationException("no"))
                    : Task.FromResult<ConflictPreview?>(new ConflictPreview(["a.txt", "b.txt"]));
            });

        await vm.LoadAsync();

        Assert.Equal((CurrentSha, SelectedSha), asked);
        Assert.True(vm.HasConflicts);
        Assert.Equal("2 files would conflict on merge", vm.ConflictText);
        Assert.Equal("a.txt\nb.txt", vm.ConflictList);

        fails = true;
        await vm.LoadAsync();

        Assert.False(vm.HasConflicts);
        Assert.Null(vm.ErrorMessage);
        vm.Dispose();
    });

    [Fact]
    public Task Load_WithUnrelatedHistories_ReadsNoConflicts() => UiThread.Run(async () =>
    {
        var asked = false;
        var vm = Create(
            new InlineUiDispatcher(),
            mergeBase: (_, _, _) => Task.FromResult<string?>(null),
            conflicts: (_, _, _) =>
            {
                asked = true;
                return Task.FromResult<ConflictPreview?>(null);
            });

        await vm.LoadAsync();

        Assert.False(asked);
        vm.Dispose();
    });

    [Fact]
    public Task Load_ShowsBothSidesAndLoadsTheFirstFileDiff() => UiThread.Run(async () =>
    {
        var ui = new InlineUiDispatcher();
        string? changedBase = null;
        string? changedSelected = null;
        string? diffPath = null;
        DiffWhitespace? diffWhitespace = null;
        var vm = Create(
            ui,
            mergeBase: (_, _, _) => Task.FromResult<string?>(MergeBaseSha),
            commits: (_, _, token) => Stream(
                [Commit("aaaaaaa", "Main work", BranchCompareSide.Current, date: CommitDate),
                 Commit("bbbbbbb", "Feature work", BranchCompareSide.Selected, isEquivalent: true, date: CommitDate)], token),
            fileChanges: (baseSha, selected, _) =>
            {
                changedBase = baseSha;
                changedSelected = selected;
                return Task.FromResult<IReadOnlyList<FileChange>>(
                    [new FileChange("a.txt", null, FileChangeStatus.Added, false)]);
            },
            fileDiff: (baseSha, selected, path, _, mode, _, _) =>
            {
                diffPath = path;
                diffWhitespace = mode;
                return Task.FromResult(DiffResult("a.txt", "new line", FileChangeStatus.Added));
            });

        await vm.LoadAsync();
        await ui.WaitForObservedAsync();

        Assert.Equal(MergeBaseSha, vm.MergeBaseSha);
        Assert.Equal("main...feature", vm.ComparisonTitle);
        Assert.Contains("1111111", vm.PinnedText);
        Assert.Contains("2222222", vm.PinnedText);
        Assert.Equal("Only in main", vm.CurrentSectionTitle);
        Assert.Equal("Only in feature", vm.SelectedSectionTitle);
        Assert.Equal("1 commit", vm.CurrentCountText);
        Assert.Equal("1 commit", vm.SelectedCountText);
        var current = Assert.Single(vm.CurrentCommits);
        Assert.Equal(("Main work", false, "aaaaaaa"), (current.Subject, current.IsEquivalent, current.ShortSha));
        Assert.Equal(RelativeDateFormatter.Format(CommitDate, Now), current.Date);
        var selected = Assert.Single(vm.SelectedCommits);
        Assert.True(selected.IsEquivalent);
        Assert.Contains("equivalent", selected.AccessibleName, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Equivalent", selected.Tooltip, StringComparison.OrdinalIgnoreCase);
        Assert.Equal((MergeBaseSha, SelectedSha), (changedBase, changedSelected));
        var file = Assert.IsType<CommitFileRow>(vm.SelectedFileRow);
        Assert.Equal("a.txt", file.File.Path);
        Assert.Equal("1 file", vm.FileCountText);
        Assert.Equal(("a.txt", (DiffWhitespace?)DiffWhitespace.Exact), (diffPath, diffWhitespace));
        Assert.Equal("a.txt", vm.DiffHeader);
        Assert.NotNull(vm.DiffLines);
        Assert.Contains(vm.DiffLines!, line => line.Text == "new line" && line.Kind == DiffLineKind.Added);
        Assert.False(vm.HasDiffPlaceholder);
        Assert.Null(vm.ErrorMessage);
        Assert.False(vm.HasError);
        Assert.False(vm.IsUnrelatedHistory);
        vm.Dispose();
    });

    [Fact]
    public Task Load_WithUnrelatedHistories_ShowsBothSidesAndSaysThereIsNoCommonHistory() => UiThread.Run(async () =>
    {
        var ui = new InlineUiDispatcher();
        var filesRead = false;
        var vm = Create(
            ui,
            mergeBase: (_, _, _) => Task.FromResult<string?>(null),
            commits: (_, _, token) => Stream(
                [Commit("aaaaaaa", "Main root", BranchCompareSide.Current),
                 Commit("bbbbbbb", "Orphan root", BranchCompareSide.Selected)], token),
            fileChanges: (_, _, _) =>
            {
                filesRead = true;
                return Task.FromResult<IReadOnlyList<FileChange>>([]);
            });

        await vm.LoadAsync();

        Assert.False(filesRead);
        Assert.True(vm.IsUnrelatedHistory);
        Assert.Null(vm.MergeBaseSha);
        Assert.Equal("1 commit", vm.CurrentCountText);
        Assert.Equal("1 commit", vm.SelectedCountText);
        Assert.Equal("Main root", Assert.Single(vm.CurrentCommits).Subject);
        Assert.Equal("Orphan root", Assert.Single(vm.SelectedCommits).Subject);
        Assert.Contains("no common history", vm.FilesEmptyText, StringComparison.Ordinal);
        Assert.Contains("no common history", vm.DiffPlaceholderText, StringComparison.Ordinal);
        Assert.True(vm.HasDiffPlaceholder);
        Assert.Null(vm.DiffLines);
        Assert.Null(vm.SelectedFileRow);
        vm.Dispose();
    });

    [Fact]
    public Task Load_WithIdenticalBranches_ShowsEmptyHintsAndNoDiff() => UiThread.Run(async () =>
    {
        var ui = new InlineUiDispatcher();
        var vm = Create(
            ui,
            mergeBase: (_, _, _) => Task.FromResult<string?>(CurrentSha),
            commits: (_, _, token) => Stream([], token),
            fileChanges: (_, _, _) => Task.FromResult<IReadOnlyList<FileChange>>([]));

        await vm.LoadAsync();

        Assert.False(vm.IsLoading);
        Assert.Empty(vm.CurrentCommits);
        Assert.Empty(vm.SelectedCommits);
        Assert.Equal("0 commits", vm.CurrentCountText);
        Assert.Equal("0 commits", vm.SelectedCountText);
        Assert.Equal("No commits only in main.", vm.CurrentEmptyText);
        Assert.Equal("No commits only in feature.", vm.SelectedEmptyText);
        Assert.Empty(vm.ChangedFiles);
        Assert.Null(vm.FileRows);
        Assert.Null(vm.SelectedFileRow);
        Assert.Equal("No files changed on feature since the merge base.", vm.FilesEmptyText);
        Assert.True(vm.ShowFilesEmptyHint);
        Assert.Equal("Select a file", vm.DiffHeader);
        Assert.True(vm.HasDiffPlaceholder);
        Assert.Null(vm.DiffLines);
        vm.Dispose();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Load_WithParseFailure_ShowsGenericErrorAndEndsLoading(bool formatFailure) => UiThread.Run(async () =>
    {
        var ui = new InlineUiDispatcher();
        Exception failure = formatFailure
            ? new FormatException("malformed record")
            : new InvalidOperationException("missing side");
        var vm = Create(
            ui,
            commits: (_, _, _) => ThrowingStream(failure),
            describeError: (summary, _) => $"{summary} Details are in the log file.");

        await vm.LoadAsync();

        Assert.False(vm.IsLoading);
        Assert.True(vm.HasError);
        Assert.Equal("Could not compare the branches. Try again. Details are in the log file.", vm.ErrorMessage);
        Assert.DoesNotContain("malformed", vm.ErrorMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("missing side", vm.ErrorMessage, StringComparison.Ordinal);
        vm.Dispose();
    });

    [Theory]
    [InlineData("win32")]
    [InlineData("canceled")]
    public Task Load_WithProcessFailureOrUncanceledCancellation_ShowsGenericErrorAndEndsLoading(string kind) =>
        UiThread.Run(async () =>
        {
            var ui = new InlineUiDispatcher();
            Exception failure = kind == "win32"
                ? new Win32Exception(2, "git is missing")
                : new OperationCanceledException("loader was stopped");
            var vm = Create(
                ui,
                mergeBase: (_, _, _) => Task.FromException<string?>(failure),
                describeError: (summary, _) => $"{summary} Details are in the log file.");

            await vm.LoadAsync();

            Assert.False(vm.IsLoading);
            Assert.True(vm.HasError);
            Assert.Equal("Could not compare the branches. Try again. Details are in the log file.", vm.ErrorMessage);
            Assert.DoesNotContain("git is missing", vm.ErrorMessage, StringComparison.Ordinal);
            Assert.DoesNotContain("loader was stopped", vm.ErrorMessage, StringComparison.Ordinal);
            vm.Dispose();
        });

    [Theory]
    [InlineData("win32")]
    [InlineData("format")]
    [InlineData("invalid")]
    [InlineData("canceled")]
    public Task FileDiff_WithExpectedFailure_ShowsGenericErrorAndStopsLoading(string kind) =>
        UiThread.Run(async () =>
        {
            var ui = new InlineUiDispatcher();
            Exception failure = kind switch
            {
                "win32" => new Win32Exception(2, "git is missing"),
                "format" => new FormatException("bad patch"),
                "invalid" => new InvalidOperationException("missing step"),
                _ => new OperationCanceledException("loader was stopped"),
            };
            var vm = Create(
                ui,
                commits: (_, _, token) => Stream([Commit("bbbbbbb", "Feature", BranchCompareSide.Selected)], token),
                fileChanges: (_, _, _) => Task.FromResult<IReadOnlyList<FileChange>>(
                    [new FileChange("a.txt", null, FileChangeStatus.Modified, false)]),
                fileDiff: (_, _, _, _, _, _, _) => Task.FromException<BoundedDiffResult>(failure),
                describeError: (summary, _) => $"{summary} Details are in the log file.");

            await vm.LoadAsync();
            await ui.WaitForObservedAsync();

            Assert.False(vm.IsDiffLoading);
            Assert.NotNull(vm.DiffLines);
            Assert.Contains(
                vm.DiffLines!,
                line => line.Text == "Could not load the diff. Try again. Details are in the log file.");
            Assert.DoesNotContain(vm.DiffLines!, line => line.Text.Contains("git is missing", StringComparison.Ordinal));
            Assert.DoesNotContain(vm.DiffLines!, line => line.Text.Contains("bad patch", StringComparison.Ordinal));
            Assert.DoesNotContain(vm.DiffLines!, line => line.Text.Contains("missing step", StringComparison.Ordinal));
            Assert.DoesNotContain(vm.DiffLines!, line => line.Text.Contains("loader was stopped", StringComparison.Ordinal));
            Assert.False(vm.HasError);
            vm.Dispose();
        });

    [Fact]
    public Task Load_WithGitError_ShowsGenericErrorAndNoRawStderr() => UiThread.Run(async () =>
    {
        var ui = new InlineUiDispatcher();
        var exception = new GitException(
            "git",
            ["log"],
            "/repo",
            128,
            "fatal: raw stderr that must not be shown");
        var vm = Create(
            ui,
            mergeBase: (_, _, _) => Task.FromException<string?>(exception),
            describeError: (summary, _) => $"{summary} Details are in the log file.");

        await vm.LoadAsync();

        Assert.False(vm.IsLoading);
        Assert.True(vm.HasError);
        Assert.Equal("Could not compare the branches. Try again. Details are in the log file.", vm.ErrorMessage);
        Assert.DoesNotContain("raw stderr", vm.ErrorMessage, StringComparison.Ordinal);
        Assert.Empty(vm.CurrentCommits);
        Assert.Empty(vm.SelectedCommits);
        vm.Dispose();
    });

    [Fact]
    public Task ChangingWhitespaceOption_ReloadsTheSelectedFileDiff() => UiThread.Run(async () =>
    {
        var ui = new InlineUiDispatcher();
        var modes = new List<DiffWhitespace>();
        var vm = Create(
            ui,
            commits: (_, _, token) => Stream([Commit("bbbbbbb", "Feature", BranchCompareSide.Selected)], token),
            fileChanges: (_, _, _) => Task.FromResult<IReadOnlyList<FileChange>>(
                [new FileChange("a.txt", null, FileChangeStatus.Modified, false)]),
            fileDiff: (_, _, _, _, mode, _, _) =>
            {
                modes.Add(mode);
                return Task.FromResult(mode == DiffWhitespace.Exact
                    ? DiffResult("a.txt", "line")
                    : new BoundedDiffResult(BoundedDiffStatus.Complete,
                    [
                        new DiffFile("a.txt", "a.txt", false, false, false, false, []),
                    ]));
            });

        await vm.LoadAsync();
        await ui.WaitForObservedAsync();
        Assert.Equal([DiffWhitespace.Exact], modes);
        Assert.Contains(vm.DiffLines!, line => line.Text == "line");

        vm.Diff.IgnoreLineEndingChanges = true;
        await ui.WaitForObservedAsync();
        Assert.Equal([DiffWhitespace.Exact, DiffWhitespace.IgnoreLineEndings, DiffWhitespace.Exact], modes);
        Assert.Contains(vm.DiffLines!, line => line.Text == WhitespaceDiff.HiddenNotice);
        Assert.Equal(WhitespaceDiff.HiddenNotice, vm.DiffHiddenNotice);
        Assert.False(vm.HasDiffPlaceholder);

        vm.Diff.IgnoreWhitespaceChanges = true;
        await ui.WaitForObservedAsync();
        Assert.Equal(
            [DiffWhitespace.Exact, DiffWhitespace.IgnoreLineEndings, DiffWhitespace.Exact, DiffWhitespace.IgnoreAll, DiffWhitespace.Exact],
            modes);
        Assert.Equal(WhitespaceDiff.HiddenNotice, vm.DiffHiddenNotice);
        vm.Dispose();
    });

    [Fact]
    public Task ChangingSelection_CancelsTheOldDiffAndIgnoresItsLateResult() => UiThread.Run(async () =>
    {
        var ui = new InlineUiDispatcher();
        var first = new TaskCompletionSource<BoundedDiffResult>();
        var second = new TaskCompletionSource<BoundedDiffResult>();
        CancellationToken firstToken = default;
        var vm = Create(
            ui,
            commits: (_, _, token) => Stream([Commit("bbbbbbb", "Feature", BranchCompareSide.Selected)], token),
            fileChanges: (_, _, _) => Task.FromResult<IReadOnlyList<FileChange>>(
                [new FileChange("a.txt", null, FileChangeStatus.Modified, false),
                 new FileChange("b.txt", null, FileChangeStatus.Modified, false)]),
            fileDiff: (_, _, path, _, _, _, token) =>
            {
                if (path == "a.txt")
                {
                    firstToken = token;
                    return first.Task;
                }

                return second.Task;
            },
            filesAsTree: false);

        await vm.LoadAsync();
        await WaitForAsync(() => firstToken.CanBeCanceled);
        Assert.Equal("a.txt", vm.SelectedFileRow?.Key);
        var secondRow = vm.FileRows!.Cast<ITreeRow>().OfType<CommitFileRow>().Single(row => row.File.Path == "b.txt");

        vm.SelectedFileRow = secondRow;
        Assert.True(firstToken.IsCancellationRequested);
        Assert.Equal("b.txt", Assert.IsType<CommitFileRow>(vm.SelectedFileRow).File.Path);

        first.SetResult(DiffResult("a.txt", "stale line"));
        second.SetResult(DiffResult("b.txt", "fresh line"));
        await ui.WaitForObservedAsync();
        await WaitForAsync(() => vm.DiffLines is not null);

        Assert.Equal("b.txt", vm.DiffHeader);
        Assert.Contains(vm.DiffLines!, line => line.Text == "fresh line");
        Assert.DoesNotContain(vm.DiffLines!, line => line.Text == "stale line");
        vm.Dispose();
    });

    [Fact]
    public Task FolderRows_ExpandAndCollapse_AndKeepTheSelectionVisible() => UiThread.Run(async () =>
    {
        var ui = new InlineUiDispatcher();
        var vm = Create(
            ui,
            commits: (_, _, token) => Stream([Commit("bbbbbbb", "Feature", BranchCompareSide.Selected)], token),
            fileChanges: (_, _, _) => Task.FromResult<IReadOnlyList<FileChange>>(
                [new FileChange("a.txt", null, FileChangeStatus.Modified, false),
                 new FileChange("dir/b.txt", null, FileChangeStatus.Modified, false),
                 new FileChange("dir/c.txt", null, FileChangeStatus.Modified, false)]),
            fileDiff: (_, _, path, _, _, _, _) => Task.FromResult(DiffResult(path, "line")));

        await vm.LoadAsync();
        await ui.WaitForObservedAsync();
        var rows = vm.FileRows!.Cast<ITreeRow>().ToList();
        var folder = Assert.Single(rows.OfType<FileFolderRow>());
        Assert.Equal("dir", folder.FolderKey);
        Assert.True(folder.IsExpanded);
        Assert.Same(rows.OfType<CommitFileRow>().First(), vm.SelectedFileRow);
        Assert.Equal("dir/b.txt", vm.DiffHeader);

        var single = rows.OfType<CommitFileRow>().Single(row => row.File.Path == "a.txt");
        vm.SelectedFileRow = single;
        await ui.WaitForObservedAsync();
        Assert.Equal("a.txt", vm.DiffHeader);
        var nested = rows.OfType<CommitFileRow>().Single(row => row.File.Path == "dir/b.txt");
        vm.SelectedFileRow = nested;
        await ui.WaitForObservedAsync();
        Assert.Equal("dir/b.txt", vm.DiffHeader);

        vm.SetFolderExpanded(folder, false);
        Assert.False(folder.IsExpanded);
        var collapsedRows = vm.FileRows!.Cast<ITreeRow>().ToList();
        Assert.DoesNotContain(collapsedRows.OfType<CommitFileRow>(), row => row.File.Path == "dir/b.txt");
        Assert.Same(folder, vm.SelectedFileRow);
        Assert.Equal("Select a file", vm.DiffHeader);
        Assert.Null(vm.DiffLines);
        Assert.True(vm.HasDiffPlaceholder);

        vm.ToggleFolder(folder);
        Assert.True(folder.IsExpanded);
        Assert.Contains(vm.FileRows!.Cast<ITreeRow>().OfType<CommitFileRow>(), row => row.File.Path == "dir/b.txt");
        vm.Dispose();
    });

    [Fact]
    public Task Load_BinaryAndRenamedFiles_UseTheRightDiffMessages() => UiThread.Run(async () =>
    {
        var ui = new InlineUiDispatcher();
        var vm = Create(
            ui,
            commits: (_, _, token) => Stream([Commit("bbbbbbb", "Feature", BranchCompareSide.Selected)], token),
            fileChanges: (_, _, _) => Task.FromResult<IReadOnlyList<FileChange>>(
                [new FileChange("image.bin", null, FileChangeStatus.Modified, false),
                 new FileChange("новое имя.txt", "old name.txt", FileChangeStatus.Renamed, false)]),
            fileDiff: (_, _, path, _, _, _, _) => Task.FromResult(path == "image.bin"
                ? new BoundedDiffResult(BoundedDiffStatus.Complete,
                    [new DiffFile("image.bin", "image.bin", true, false, false, false, [])])
                : new BoundedDiffResult(BoundedDiffStatus.Complete,
                    [new DiffFile("old name.txt", "новое имя.txt", false, false, false, true, [])])));

        await vm.LoadAsync();
        await ui.WaitForObservedAsync();
        Assert.Equal("image.bin", vm.DiffHeader);
        Assert.Contains(vm.DiffLines!, line => line.Text == "Binary file");

        var renameRow = vm.FileRows!.Cast<ITreeRow>().OfType<CommitFileRow>()
            .Single(row => row.File.Path == "новое имя.txt");
        vm.SelectedFileRow = renameRow;
        await ui.WaitForObservedAsync();
        Assert.Contains("old name.txt", vm.DiffHeader);
        Assert.Contains(vm.DiffLines!, line => line.Text.StartsWith("Renamed from old name.txt", StringComparison.Ordinal));
        vm.Dispose();
    });

    [Fact]
    public Task DiffError_UsesTheGenericMessageOnly() => UiThread.Run(async () =>
    {
        var ui = new InlineUiDispatcher();
        var vm = Create(
            ui,
            commits: (_, _, token) => Stream([Commit("bbbbbbb", "Feature", BranchCompareSide.Selected)], token),
            fileChanges: (_, _, _) => Task.FromResult<IReadOnlyList<FileChange>>(
                [new FileChange("a.txt", null, FileChangeStatus.Modified, false)]),
            fileDiff: (_, _, _, _, _, _, _) => Task.FromException<BoundedDiffResult>(
                new GitException("git", ["diff"], "/repo", 128, "fatal: secret stderr")),
            describeError: (summary, _) => $"{summary} Details are in the log file.");

        await vm.LoadAsync();
        await ui.WaitForObservedAsync();

        var line = Assert.Single(vm.DiffLines!);
        Assert.Equal(DiffLineKind.Message, line.Kind);
        Assert.Contains("Could not load the diff. Try again.", line.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret stderr", line.Text, StringComparison.Ordinal);
        Assert.False(vm.HasDiffPlaceholder);
        vm.Dispose();
    });

    [Fact]
    public Task ActivateCommit_RaisesItsSha() => UiThread.Run(async () =>
    {
        var ui = new InlineUiDispatcher();
        var vm = Create(
            ui,
            commits: (_, _, token) => Stream([Commit("aaaaaaa", "Main", BranchCompareSide.Current)], token),
            fileChanges: (_, _, _) => Task.FromResult<IReadOnlyList<FileChange>>([]));
        await vm.LoadAsync();
        await ui.WaitForObservedAsync();
        string? activated = null;
        vm.CommitActivated += sha => activated = sha;
        vm.ActivateCommit(vm.CurrentCommits[0]);
        Assert.Equal("aaaaaaa", activated);
        vm.Dispose();
    });

    [Fact]
    public Task PreviewCommit_LoadsCommitChangesAndDiff_WithoutActivating_AndReturnsToBranchChanges() => UiThread.Run(async () =>
    {
        var ui = new InlineUiDispatcher();
        string? changesSha = null;
        string? diffSha = null;
        string? diffPath = null;
        string? diffOldPath = null;
        DiffWhitespace? diffWhitespace = null;
        var changesCalls = 0;
        var seed = Commit("bbbbbbb", "Feature two", BranchCompareSide.Selected);
        var vm = Create(
            ui,
            commits: (_, _, token) => Stream([Commit("aaaaaaa", "Main", BranchCompareSide.Current), seed], token),
            fileChanges: (_, _, _) => Task.FromResult<IReadOnlyList<FileChange>>(
                [new FileChange("branch.txt", null, FileChangeStatus.Added, false)]),
            fileDiff: (_, _, path, _, _, _, _) => Task.FromResult(DiffResult(path, "branch line", FileChangeStatus.Added)),
            commitFileChanges: (sha, _) =>
            {
                changesCalls++;
                changesSha = sha;
                return Task.FromResult<IReadOnlyList<FileChange>>(
                    [new FileChange("feature.txt", null, FileChangeStatus.Modified, false),
                     new FileChange("new name.txt", "old name.txt", FileChangeStatus.Renamed, false)]);
            },
            commitFileDiff: (sha, path, oldPath, mode, _, _) =>
            {
                diffSha = sha;
                diffPath = path;
                diffOldPath = oldPath;
                diffWhitespace = mode;
                return Task.FromResult(DiffResult(path, "commit line"));
            });
        await vm.LoadAsync();
        await ui.WaitForObservedAsync();
        var commit = Assert.Single(vm.SelectedCommits);
        var activated = new List<string>();
        vm.CommitActivated += activated.Add;

        vm.PreviewCommit(commit);
        vm.PreviewCommit(commit);
        await ui.WaitForObservedAsync();

        Assert.Equal(1, changesCalls);
        Assert.Equal("bbbbbbb", changesSha);
        Assert.True(vm.IsPreviewingCommit);
        Assert.Equal("Changes in bbbbbbb", vm.FilesTitle);
        Assert.Equal("bbbbbbb Feature two", vm.FilesTitleTooltip);
        Assert.Equal(["feature.txt", "new name.txt"], vm.ChangedFiles.Select(file => file.Path));
        Assert.Equal("2 files", vm.FileCountText);
        Assert.Equal("feature.txt", Assert.IsType<CommitFileRow>(vm.SelectedFileRow).File.Path);
        Assert.Equal(("bbbbbbb", "feature.txt", (string?)null, (DiffWhitespace?)DiffWhitespace.Exact),
            (diffSha, diffPath, diffOldPath, diffWhitespace));
        Assert.Equal("feature.txt", vm.DiffHeader);
        Assert.Contains(vm.DiffLines!, line => line.Text == "commit line");
        Assert.Empty(activated);

        var renameRow = vm.FileRows!.Cast<ITreeRow>().OfType<CommitFileRow>()
            .Single(row => row.File.Path == "new name.txt");
        vm.SelectedFileRow = renameRow;
        await ui.WaitForObservedAsync();
        Assert.Equal(("bbbbbbb", "new name.txt", (string?)"old name.txt"),
            (diffSha, diffPath, diffOldPath));
        Assert.Equal("old name.txt -> new name.txt", vm.DiffHeader);
        Assert.Empty(activated);

        vm.ShowBranchChanges();
        await ui.WaitForObservedAsync();
        Assert.False(vm.IsPreviewingCommit);
        Assert.Equal("Changed files", vm.FilesTitle);
        Assert.Equal("Changed files", vm.FilesTitleTooltip);
        Assert.Equal(["branch.txt"], vm.ChangedFiles.Select(file => file.Path));
        Assert.Equal("branch.txt", vm.DiffHeader);
        Assert.Contains(vm.DiffLines!, line => line.Text == "branch line");
        Assert.Empty(activated);
        vm.Dispose();
    });

    [Fact]
    public Task ShowBranchChanges_KeepsTheSelectedBranchFile() => UiThread.Run(async () =>
    {
        var ui = new InlineUiDispatcher();
        var seed = Commit("bbbbbbb", "Feature", BranchCompareSide.Selected);
        var vm = Create(
            ui,
            commits: (_, _, token) => Stream([seed], token),
            fileChanges: (_, _, _) => Task.FromResult<IReadOnlyList<FileChange>>(
                [new FileChange("a.txt", null, FileChangeStatus.Modified, false),
                 new FileChange("b.txt", null, FileChangeStatus.Modified, false)]),
            fileDiff: (_, _, path, _, _, _, _) => Task.FromResult(DiffResult(path, $"branch {path}")),
            commitFileChanges: (_, _) => Task.FromResult<IReadOnlyList<FileChange>>(
                [new FileChange("preview.txt", null, FileChangeStatus.Modified, false)]),
            commitFileDiff: (_, path, _, _, _, _) => Task.FromResult(DiffResult(path, "preview line")),
            filesAsTree: false);
        await vm.LoadAsync();
        await ui.WaitForObservedAsync();
        var commit = Assert.Single(vm.SelectedCommits);
        var branchB = vm.FileRows!.Cast<ITreeRow>().OfType<CommitFileRow>()
            .Single(row => row.File.Path == "b.txt");
        vm.SelectedFileRow = branchB;
        await ui.WaitForObservedAsync();
        Assert.Equal("b.txt", vm.DiffHeader);

        vm.PreviewCommit(commit);
        await ui.WaitForObservedAsync();
        Assert.Equal("preview.txt", vm.DiffHeader);
        Assert.Single(vm.ChangedFiles);

        vm.ShowBranchChanges();
        await ui.WaitForObservedAsync();
        Assert.Equal("b.txt", Assert.IsType<CommitFileRow>(vm.SelectedFileRow).File.Path);
        Assert.Equal("b.txt", vm.DiffHeader);
        Assert.Contains(vm.DiffLines!, line => line.Text == "branch b.txt");
        vm.Dispose();
    });

    [Fact]
    public Task PreviewCommit_FolderTree_IsSeparateFromTheBranchTree() => UiThread.Run(async () =>
    {
        var ui = new InlineUiDispatcher();
        var seed = Commit("bbbbbbb", "Feature", BranchCompareSide.Selected);
        var vm = Create(
            ui,
            commits: (_, _, token) => Stream([seed], token),
            fileChanges: (_, _, _) => Task.FromResult<IReadOnlyList<FileChange>>(
                [new FileChange("dir/branch.txt", null, FileChangeStatus.Modified, false)]),
            fileDiff: (_, _, path, _, _, _, _) => Task.FromResult(DiffResult(path, "branch line")),
            commitFileChanges: (_, _) => Task.FromResult<IReadOnlyList<FileChange>>(
                [new FileChange("dir/preview.txt", null, FileChangeStatus.Modified, false)]),
            commitFileDiff: (_, path, _, _, _, _) => Task.FromResult(DiffResult(path, "preview line")));
        await vm.LoadAsync();
        await ui.WaitForObservedAsync();
        var commit = Assert.Single(vm.SelectedCommits);
        var branchFolder = vm.FileRows!.Cast<ITreeRow>().OfType<FileFolderRow>().Single();
        vm.SetFolderExpanded(branchFolder, false);
        Assert.False(branchFolder.IsExpanded);

        vm.PreviewCommit(commit);
        await ui.WaitForObservedAsync();
        var previewFolder = Assert.Single(vm.FileRows!.Cast<ITreeRow>().OfType<FileFolderRow>());
        Assert.True(previewFolder.IsExpanded);
        vm.SetFolderExpanded(previewFolder, false);
        Assert.False(previewFolder.IsExpanded);

        vm.ShowBranchChanges();
        await ui.WaitForObservedAsync();
        var restoredFolder = Assert.Single(vm.FileRows!.Cast<ITreeRow>().OfType<FileFolderRow>());
        Assert.False(restoredFolder.IsExpanded);
        Assert.DoesNotContain(vm.FileRows!.Cast<ITreeRow>().OfType<CommitFileRow>(),
            row => row.File.Path == "dir/branch.txt");
        vm.Dispose();
    });

    [Fact]
    public Task ChangingWhitespaceOption_ReloadsThePreviewDiff() => UiThread.Run(async () =>
    {
        var ui = new InlineUiDispatcher();
        var modes = new List<(string Sha, string Path, DiffWhitespace Mode)>();
        var branchModes = new List<DiffWhitespace>();
        var seed = Commit("bbbbbbb", "Feature", BranchCompareSide.Selected);
        var vm = Create(
            ui,
            commits: (_, _, token) => Stream([seed], token),
            fileChanges: (_, _, _) => Task.FromResult<IReadOnlyList<FileChange>>(
                [new FileChange("branch.txt", null, FileChangeStatus.Modified, false)]),
            fileDiff: (_, _, _, _, mode, _, _) =>
            {
                branchModes.Add(mode);
                return Task.FromResult(DiffResult("branch.txt", "branch line"));
            },
            commitFileChanges: (_, _) => Task.FromResult<IReadOnlyList<FileChange>>(
                [new FileChange("a.txt", null, FileChangeStatus.Modified, false)]),
            commitFileDiff: (sha, path, _, mode, _, _) =>
            {
                modes.Add((sha, path, mode));
                return Task.FromResult(mode == DiffWhitespace.Exact
                    ? DiffResult("a.txt", "line")
                    : new BoundedDiffResult(BoundedDiffStatus.Complete,
                    [
                        new DiffFile("a.txt", "a.txt", false, false, false, false, []),
                    ]));
            });
        await vm.LoadAsync();
        await ui.WaitForObservedAsync();
        var commit = Assert.Single(vm.SelectedCommits);
        vm.PreviewCommit(commit);
        await ui.WaitForObservedAsync();
        Assert.Equal([("bbbbbbb", "a.txt", DiffWhitespace.Exact)], modes);
        Assert.Contains(vm.DiffLines!, line => line.Text == "line");

        vm.Diff.IgnoreLineEndingChanges = true;
        await ui.WaitForObservedAsync();
        Assert.Equal(
            [("bbbbbbb", "a.txt", DiffWhitespace.Exact),
             ("bbbbbbb", "a.txt", DiffWhitespace.IgnoreLineEndings),
             ("bbbbbbb", "a.txt", DiffWhitespace.Exact)],
            modes);
        Assert.Equal([DiffWhitespace.Exact], branchModes);
        Assert.Equal(WhitespaceDiff.HiddenNotice, vm.DiffHiddenNotice);
        Assert.False(vm.HasDiffPlaceholder);
        vm.Dispose();
    });

    [Fact]
    public Task PreviewCommit_EmptyCommit_ShowsTheHint() => UiThread.Run(async () =>
    {
        var ui = new InlineUiDispatcher();
        var seed = Commit("bbbbbbb", "Empty commit", BranchCompareSide.Selected);
        var vm = Create(
            ui,
            commits: (_, _, token) => Stream([seed], token),
            fileChanges: (_, _, _) => Task.FromResult<IReadOnlyList<FileChange>>([]));
        await vm.LoadAsync();
        await ui.WaitForObservedAsync();
        var commit = Assert.Single(vm.SelectedCommits);
        var activated = false;
        vm.CommitActivated += _ => activated = true;

        vm.PreviewCommit(commit);
        await ui.WaitForObservedAsync();

        Assert.True(vm.IsPreviewingCommit);
        Assert.False(activated);
        Assert.Empty(vm.ChangedFiles);
        Assert.Null(vm.FileRows);
        Assert.Null(vm.SelectedFileRow);
        Assert.Equal("0 files", vm.FileCountText);
        Assert.Equal("No file changes in this commit.", vm.FilesEmptyText);
        Assert.Equal("No file changes in this commit.", vm.DiffPlaceholderText);
        Assert.True(vm.HasDiffPlaceholder);
        Assert.Null(vm.DiffLines);
        Assert.False(vm.HasError);
        vm.Dispose();
    });

    [Theory]
    [InlineData("changes")]
    [InlineData("diff")]
    public Task PreviewCommit_ReadFailure_ShowsGenericMessageWithoutHidingTheComparison(string kind) =>
        UiThread.Run(async () =>
        {
            var ui = new InlineUiDispatcher();
            var exception = new GitException("git", ["show"], "/repo", 128, "fatal: secret stderr");
            var featureSeed = Commit("bbbbbbb", "Feature", BranchCompareSide.Selected);
            var mainSeed = Commit("aaaaaaa", "Main", BranchCompareSide.Current);
            Func<string, CancellationToken, Task<IReadOnlyList<FileChange>>> commitChanges = kind == "changes"
                ? (_, _) => Task.FromException<IReadOnlyList<FileChange>>(exception)
                : (_, _) => Task.FromResult<IReadOnlyList<FileChange>>(
                    [new FileChange("a.txt", null, FileChangeStatus.Modified, false)]);
            Func<string, string, string?, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>>? commitDiff =
                kind == "diff"
                    ? (_, _, _, _, _, _) => Task.FromException<BoundedDiffResult>(exception)
                    : null;
            var vm = Create(
                ui,
                commits: (_, _, token) => Stream([mainSeed, featureSeed], token),
                fileChanges: (_, _, _) => Task.FromResult<IReadOnlyList<FileChange>>(
                    [new FileChange("branch.txt", null, FileChangeStatus.Modified, false)]),
                fileDiff: (_, _, path, _, _, _, _) => Task.FromResult(DiffResult(path, "branch line")),
                commitFileChanges: commitChanges,
                commitFileDiff: commitDiff,
                describeError: (summary, _) => $"{summary} Details are in the log file.");
            await vm.LoadAsync();
            await ui.WaitForObservedAsync();
            var commit = Assert.Single(vm.SelectedCommits);

            vm.PreviewCommit(commit);
            await ui.WaitForObservedAsync();

            Assert.False(vm.HasError);
            Assert.Null(vm.ErrorMessage);
            Assert.Equal(["Main"], vm.CurrentCommits.Select(item => item.Subject));
            Assert.Equal(["Feature"], vm.SelectedCommits.Select(item => item.Subject));
            if (kind == "changes")
            {
                Assert.Equal("Could not load the commit changes. Try again. Details are in the log file.", vm.FilesEmptyText);
                Assert.Equal(vm.FilesEmptyText, vm.DiffPlaceholderText);
                Assert.DoesNotContain("secret stderr", vm.FilesEmptyText, StringComparison.Ordinal);
                Assert.Null(vm.DiffLines);
            }
            else
            {
                Assert.NotNull(vm.DiffLines);
                Assert.Contains(vm.DiffLines!,
                    line => line.Text == "Could not load the diff. Try again. Details are in the log file.");
                Assert.DoesNotContain(vm.DiffLines!, line => line.Text.Contains("secret stderr", StringComparison.Ordinal));
                Assert.False(vm.HasDiffPlaceholder);
            }

            vm.Dispose();
        });

    [Fact]
    public Task PreviewCommit_RapidSwitch_CancelsOldLoadAndIgnoresItsLateResult() => UiThread.Run(async () =>
    {
        var ui = new InlineUiDispatcher();
        var first = new TaskCompletionSource<IReadOnlyList<FileChange>>();
        var second = new TaskCompletionSource<IReadOnlyList<FileChange>>();
        CancellationToken firstToken = default;
        var firstSeed = Commit("bbbbbbb", "First", BranchCompareSide.Selected);
        var secondSeed = Commit("ccccccc", "Second", BranchCompareSide.Selected);
        var vm = Create(
            ui,
            commits: (_, _, token) => Stream([firstSeed, secondSeed], token),
            fileChanges: (_, _, _) => Task.FromResult<IReadOnlyList<FileChange>>(
                [new FileChange("branch.txt", null, FileChangeStatus.Modified, false)]),
            commitFileChanges: (sha, token) =>
            {
                if (sha == "bbbbbbb")
                {
                    firstToken = token;
                    return first.Task;
                }

                return second.Task;
            },
            commitFileDiff: (_, path, _, _, _, _) => Task.FromResult(DiffResult(path, "line")));
        await vm.LoadAsync();
        await ui.WaitForObservedAsync();
        var firstCommit = vm.SelectedCommits.Single(item => item.Sha == "bbbbbbb");
        var secondCommit = vm.SelectedCommits.Single(item => item.Sha == "ccccccc");

        vm.PreviewCommit(firstCommit);
        await WaitForAsync(() => firstToken.CanBeCanceled);
        vm.PreviewCommit(secondCommit);
        Assert.True(firstToken.IsCancellationRequested);

        second.SetResult([new FileChange("second.txt", null, FileChangeStatus.Modified, false)]);
        await WaitForAsync(() => vm.DiffHeader == "second.txt" && vm.DiffLines is { Count: > 0 });
        Assert.Equal("Changes in ccccccc", vm.FilesTitle);
        Assert.Equal(["second.txt"], vm.ChangedFiles.Select(file => file.Path));

        first.SetResult([new FileChange("first.txt", null, FileChangeStatus.Modified, false)]);
        await ui.WaitForObservedAsync();
        Assert.Equal("Changes in ccccccc", vm.FilesTitle);
        Assert.Equal(["second.txt"], vm.ChangedFiles.Select(file => file.Path));
        Assert.Equal("second.txt", vm.DiffHeader);
        vm.Dispose();
    });

    [Fact]
    public Task Dispose_CancelsPreviewLoadsAndClearsState() => UiThread.Run(async () =>
    {
        var ui = new InlineUiDispatcher();
        var changesStarted = new TaskCompletionSource();
        CancellationToken changesToken = default;
        var seed = Commit("bbbbbbb", "Feature", BranchCompareSide.Selected);
        var vm = Create(
            ui,
            commits: (_, _, token) => Stream([seed], token),
            commitFileChanges: async (_, token) =>
            {
                changesToken = token;
                changesStarted.SetResult();
                await Task.Delay(Timeout.Infinite, token);
                return [];
            });
        await vm.LoadAsync();
        await ui.WaitForObservedAsync();
        var commit = Assert.Single(vm.SelectedCommits);

        vm.PreviewCommit(commit);
        await changesStarted.Task;
        vm.Dispose();

        Assert.True(changesToken.IsCancellationRequested);
        Assert.False(vm.IsPreviewingCommit);
        Assert.Empty(vm.CurrentCommits);
        Assert.Empty(vm.SelectedCommits);
        Assert.Empty(vm.ChangedFiles);
        Assert.Null(vm.FileRows);
        Assert.Null(vm.SelectedFileRow);
        Assert.Null(vm.DiffLines);
        Assert.False(vm.HasDiffPlaceholder);

        var diffStarted = new TaskCompletionSource();
        CancellationToken diffToken = default;
        var diffVm = Create(
            ui,
            commits: (_, _, token) => Stream([seed], token),
            commitFileChanges: (_, _) => Task.FromResult<IReadOnlyList<FileChange>>(
                [new FileChange("a.txt", null, FileChangeStatus.Modified, false)]),
            commitFileDiff: async (_, _, _, _, _, token) =>
            {
                diffToken = token;
                diffStarted.SetResult();
                await Task.Delay(Timeout.Infinite, token);
                return new BoundedDiffResult(BoundedDiffStatus.Complete, []);
            });
        await diffVm.LoadAsync();
        await ui.WaitForObservedAsync();
        diffVm.PreviewCommit(Assert.Single(diffVm.SelectedCommits));
        await diffStarted.Task;
        diffVm.Dispose();

        Assert.True(diffToken.IsCancellationRequested);
        Assert.Null(diffVm.DiffLines);
        Assert.False(diffVm.HasDiffPlaceholder);
    });

    [Fact]
    public Task Dispose_CancelsLoadAndClearsState() => UiThread.Run(async () =>
    {
        var ui = new InlineUiDispatcher();
        var started = new TaskCompletionSource();
        CancellationToken loadToken = default;
        var diffCalls = 0;
        var disposeVm = Create(
            ui,
            mergeBase: async (_, _, token) =>
            {
                loadToken = token;
                started.SetResult();
                await Task.Delay(Timeout.Infinite, token);
                return null;
            });

        var loading = disposeVm.LoadAsync();
        await started.Task;
        disposeVm.Dispose();
        Assert.True(loadToken.IsCancellationRequested);
        Assert.Empty(disposeVm.CurrentCommits);
        Assert.Empty(disposeVm.SelectedCommits);
        Assert.Empty(disposeVm.ChangedFiles);
        Assert.Null(disposeVm.FileRows);
        Assert.Null(disposeVm.SelectedFileRow);
        Assert.Null(disposeVm.DiffLines);
        Assert.False(disposeVm.HasDiffPlaceholder);
        await loading;
        Assert.False(disposeVm.HasError);
        Assert.Null(disposeVm.ErrorMessage);

        var diff = new DiffDisplayViewModel();
        var disposed = Create(
            ui,
            diff: diff,
            commits: (_, _, token) => Stream([Commit("bbbbbbb", "Feature", BranchCompareSide.Selected)], token),
            fileChanges: (_, _, _) => Task.FromResult<IReadOnlyList<FileChange>>(
                [new FileChange("a.txt", null, FileChangeStatus.Modified, false)]),
            fileDiff: (_, _, _, _, _, _, _) =>
            {
                diffCalls++;
                return Task.FromResult(DiffResult("a.txt", "line"));
            });
        await disposed.LoadAsync();
        await ui.WaitForObservedAsync();
        var calls = diffCalls;
        disposed.Dispose();
        diff.IgnoreWhitespaceChanges = true;
        Assert.Equal(calls, diffCalls);
    });

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail("The condition was not met.");
            }

            await Task.Delay(5);
        }
    }

    private static BranchCompareViewModel Create(
        InlineUiDispatcher ui,
        Func<string, string, CancellationToken, Task<string?>>? mergeBase = null,
        Func<string, string, CancellationToken, IAsyncEnumerable<BranchCompareCommit>>? commits = null,
        Func<string, string, CancellationToken, Task<IReadOnlyList<FileChange>>>? fileChanges = null,
        Func<string, string, string, string?, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>>? fileDiff = null,
        bool filesAsTree = true,
        DiffDisplayViewModel? diff = null,
        Func<string, Exception, string>? describeError = null,
        Func<string, CancellationToken, Task<IReadOnlyList<FileChange>>>? commitFileChanges = null,
        Func<string, string, string?, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>>? commitFileDiff = null,
        Func<string, string, CancellationToken, Task<ConflictPreview?>>? conflicts = null) =>
        new(
            session: null,
            ui,
            syntax: null,
            fileLog: null,
            diff ?? new DiffDisplayViewModel(),
            "main",
            CurrentSha,
            "feature",
            SelectedSha,
            () => filesAsTree,
            mergeBase ?? ((_, _, _) => Task.FromResult<string?>(MergeBaseSha)),
            commits ?? ((_, _, token) => Stream([], token)),
            fileChanges ?? ((_, _, _) => Task.FromResult<IReadOnlyList<FileChange>>([])),
            fileDiff ?? ((_, _, _, _, _, _, _) => Task.FromResult(new BoundedDiffResult(BoundedDiffStatus.Complete, []))),
            commitFileChanges ?? ((_, _) => Task.FromResult<IReadOnlyList<FileChange>>([])),
            commitFileDiff ?? ((_, _, _, _, _, _) => Task.FromResult(new BoundedDiffResult(BoundedDiffStatus.Complete, []))),
            describeError,
            clock: () => Now,
            readConflicts: conflicts);

    private static BranchCompareCommit Commit(
        string sha,
        string subject,
        BranchCompareSide side,
        bool isEquivalent = false,
        DateTimeOffset? date = null) =>
        new(
            new Commit(sha, [], "Ada", "ada@example.com", date ?? CommitDate, subject),
            side,
            isEquivalent);

    private static async IAsyncEnumerable<BranchCompareCommit> Stream(
        IEnumerable<BranchCompareCommit> commits,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var commit in commits)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            yield return commit;
        }
    }

    private static async IAsyncEnumerable<BranchCompareCommit> ThrowingStream(Exception? exception)
    {
        await Task.Yield();
        if (exception is null)
        {
            yield break;
        }

        throw exception;
    }

    private static BoundedDiffResult DiffResult(
        string path,
        string addedText,
        FileChangeStatus status = FileChangeStatus.Modified) =>
        new(
            BoundedDiffStatus.Complete,
            [
                new DiffFile(
                    status == FileChangeStatus.Added ? string.Empty : path,
                    path,
                    false,
                    status == FileChangeStatus.Added,
                    false,
                    false,
                    [new DiffHunk("@@ -0,0 +1 @@", [new DiffLine(DiffLineKind.Added, null, 1, addedText)])]),
            ]);
}
