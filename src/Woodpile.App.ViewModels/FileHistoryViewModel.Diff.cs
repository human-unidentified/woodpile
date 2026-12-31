using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

public sealed partial class FileHistoryViewModel
{
    private const string DiffTooLargeMessage = "Diff is too large to display.";
    private const string DiffTimedOutMessage = "Diff took too long. Try again.";

    private readonly Func<string, string?, string?, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>>? _commitDiff;
    private readonly Func<string, string, string?, string?, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>>? _comparisonDiff;
    private readonly Func<string, CancellationToken, Task<IReadOnlyList<FileChange>>>? _commitChanges;
    private readonly Func<string, string, CancellationToken, Task<IReadOnlyList<FileChange>>>? _comparisonChanges;
    private readonly Func<PatchReadBudget> _createBudget;

    public LargeDiffState LargeDiff { get; } = new();

    partial void OnDiffLinesChanged(IReadOnlyList<DiffLine>? value)
    {
        if (value is null)
        {
            DiffImages = null;
            LargeDiff.Notice = null;
        }
    }

    private bool HasDiffSource => _session is not null || _commitDiff is not null || _comparisonDiff is not null;

    private Task LoadDiffAsync(IReadOnlyList<FileHistoryEntry> selected, string header) =>
        LoadDiffCoreAsync(selected, pin: null, header);

    private async Task LoadDiffCoreAsync(IReadOnlyList<FileHistoryEntry> selected, BlamePin? pin, string header)
    {
        _diffNeedsReload = false;
        CancellationSources.CancelAndDispose(ref _diffCancellation);
        _diffVersion++;
        var diffVersion = _diffVersion;
        var contextVersion = _contextVersion;
        var pinVersion = pin?.Version ?? 0;
        LargeDiff.Begin(
            $"{pin?.Commit.Sha}\n{string.Join('\n', selected.Select(entry => $"{entry.Sha} {entry.Path}"))}",
            () => _ui.Observe(LoadDiffCoreAsync(selected, pin, header), "Show large diff"));

        if (_staleDiff is null)
        {
            var owner = ++_staleOwnerVersion;
            _staleDiff = new StaleContentTimer(_ui, () => ClearStaleLines(owner));
        }

        if (DiffLines is { Count: > 0 })
        {
            IsDiffOutdated = true;
        }
        else
        {
            // With nothing old on screen, this click gets its own limit,
            // unless that limit still runs: a quick step keeps it.
            DiffLines = null;
            DiffHiddenNotice = null;
            if (_staleDiff is not { IsRunning: true })
            {
                _staleDiff.Stop();
            }
        }

        _staleDiff.Start();

        var cancellation = pin is not null && pin.Token.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(pin.Token)
            : new CancellationTokenSource();
        _diffCancellation = cancellation;
        var token = cancellation.Token;
        try
        {
            using var budget = LargeDiff.Limit is null ? LargeDiffState.CreateBudget(showsAll: true) : _createBudget();
            var isFolder = pin is null && _currentQuery?.IsFolder == true;
            var folderPath = isFolder ? _currentQuery!.Path : string.Empty;
            string? diffPath;
            string? diffOldPath;
            if (pin is not null)
            {
                diffPath = pin.Commit.Path;
                diffOldPath = pin.Commit.PreviousPath is { Length: > 0 } previous
                    && !string.Equals(previous, pin.Commit.Path, StringComparison.Ordinal)
                        ? previous
                        : null;
            }
            else
            {
                diffPath = isFolder
                    ? folderPath.Length > 0 ? folderPath : null
                    : selected[0].Path;
                if (isFolder)
                {
                    diffOldPath = null;
                }
                else if (selected.Count == 1)
                {
                    diffOldPath = selected[0].OldPath;
                }
                else
                {
                    var from = selected[1];
                    var to = selected[0];
                    diffPath = to.Path;
                    diffOldPath = string.Equals(from.Path, to.Path, StringComparison.Ordinal) ? null : from.Path;
                }
            }

            IReadOnlyList<FileChange>? changes = null;
            IReadOnlyList<FileChange>? filteredChanges = null;
            if (isFolder && _whitespace != DiffWhitespace.Exact)
            {
                using var changesCancellation =
                    CancellationTokenSource.CreateLinkedTokenSource(token, budget.TimeoutToken);
                try
                {
                    changes = await ReadChangesAsync(selected, changesCancellation.Token);
                }
                catch (OperationCanceledException)
                {
                    if (token.IsCancellationRequested)
                    {
                        throw;
                    }

                    if (budget.IsTimedOut)
                    {
                        await PublishDiffMessageAsync(contextVersion, diffVersion, pinVersion, DiffTimedOutMessage, token);
                        return;
                    }

                    throw;
                }

                if (await TryPublishTimeoutAsync(contextVersion, diffVersion, pinVersion, budget, token))
                {
                    return;
                }

                filteredChanges = changes is null ? null : FilterChanges(changes, folderPath);
            }

            var visible = await ReadDiffBoundedAsync(
                selected,
                pin,
                diffPath,
                diffOldPath,
                _whitespace,
                budget,
                token);
            token.ThrowIfCancellationRequested();
            if (await TryPublishTimeoutAsync(contextVersion, diffVersion, pinVersion, budget, token))
            {
                return;
            }

            if (StatusMessage(visible.Status) is { } visibleError)
            {
                await PublishDiffMessageAsync(contextVersion, diffVersion, pinVersion, visibleError, token);
                return;
            }

            var isCut = visible.Files.Any(file => file.IsTooLarge);
            if (isCut && !isFolder)
            {
                await PublishLargeDiffAsync(contextVersion, diffVersion, pinVersion, header, token);
                return;
            }

            BoundedDiffResult? exact = null;
            if (!isCut && _whitespace != DiffWhitespace.Exact && ShouldReadExact(visible, filteredChanges, isFolder, changes))
            {
                if (await TryPublishTimeoutAsync(contextVersion, diffVersion, pinVersion, budget, token))
                {
                    return;
                }

                exact = await ReadDiffBoundedAsync(
                    selected,
                    pin,
                    diffPath,
                    diffOldPath,
                    DiffWhitespace.Exact,
                    budget,
                    token);
                token.ThrowIfCancellationRequested();
                if (await TryPublishTimeoutAsync(contextVersion, diffVersion, pinVersion, budget, token))
                {
                    return;
                }

                if (StatusMessage(exact.Status) is { } exactError)
                {
                    await PublishDiffMessageAsync(contextVersion, diffVersion, pinVersion, exactError, token);
                    return;
                }

                // The exact read of a folder stops at the large file, so it lacks the files after it.
                if (isFolder && exact.Files.Any(file => file.IsTooLarge))
                {
                    exact = null;
                    isCut = true;
                }
            }

            if (await TryPublishTimeoutAsync(contextVersion, diffVersion, pinVersion, budget, token))
            {
                return;
            }

            var singleFile = !isFolder;
            var built = FileHistoryDiffBuilder.Build(visible.Files, exact?.Files, singleFile);
            var builtLines = built.Lines;
            if (builtLines.Count == 0)
            {
                builtLines = [new DiffLine(DiffLineKind.Context, null, null, singleFile ? "No changes for this file." : "No changes.")];
            }

            var picture = !isFolder && _session is { } repo && visible.Files.Count == 1
                ? await ImagePreviewReader.ReadAsync(
                    repo.Runner, repo.RepoPath, visible.Files[0], pin?.Commit.Sha ?? selected[0].Sha, workingPath: null,
                    ImagePreviewReader.MaxBytes, token)
                : null;
            if (picture is not null && visible.Files[0].IsBinary)
            {
                builtLines = [];
            }

            await _ui.InvokeAsync(async () =>
            {
                if (!IsDiffCurrent(contextVersion, diffVersion, pinVersion, token))
                {
                    return;
                }

                if (budget.IsTimedOut)
                {
                    ShowDiff(DiffTimedOutMessage, []);
                    return;
                }

                var deadline = _staleDiff?.LimitFor(token) ?? Task.CompletedTask;
                IReadOnlyList<DiffLine> shown;
                if (builtLines.Count == 1
                    && builtLines[0].Kind == DiffLineKind.Context
                    && built.Sources.Count == 0)
                {
                    shown = builtLines;
                }
                else if (_syntax is { } syntax
                    && _session is { } session
                    && built.Sources.Any(source => source is not null))
                {
                    shown = await syntax.ColorAsync(
                        new SyntaxRepository(session.RepoPath, session.Runner),
                        IsOpen && !_isCovered(),
                        deadline,
                        builtLines,
                        built.Sources,
                        token);
                }
                else
                {
                    shown = builtLines;
                }

                if (!IsDiffCurrent(contextVersion, diffVersion, pinVersion, token))
                {
                    return;
                }

                if (budget.IsTimedOut)
                {
                    ShowDiff(DiffTimedOutMessage, []);
                    return;
                }

                ShowDiff(header, shown, built.HiddenNotice, picture is null ? null : [picture]);
                LargeDiff.Notice = isCut ? LargeDiffState.SomeMessage : null;
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            await _ui.InvokeAsync(() =>
            {
                if (!IsDiffCurrent(contextVersion, diffVersion, pinVersion, token))
                {
                    return;
                }

                ShowDiff(_describeError("Could not load the diff. Try again.", exception), []);
            });
        }
    }

    private static bool ShouldReadExact(
        BoundedDiffResult visible,
        IReadOnlyList<FileChange>? filteredChanges,
        bool isFolder,
        IReadOnlyList<FileChange>? changes)
    {
        if (!isFolder || filteredChanges is not { Count: > 0 })
        {
            return visible.Files.All(WhitespaceDiff.CanHide);
        }

        return filteredChanges.Any(change => CanHideChange(visible.Files, change))
            || (changes is { Count: 0 } && visible.Files.All(WhitespaceDiff.CanHide));
    }

    private async Task<bool> TryPublishTimeoutAsync(
        long contextVersion,
        long diffVersion,
        long pinVersion,
        PatchReadBudget budget,
        CancellationToken token)
    {
        if (!budget.IsTimedOut)
        {
            return false;
        }

        await PublishDiffMessageAsync(contextVersion, diffVersion, pinVersion, DiffTimedOutMessage, token);
        return true;
    }

    private static string? StatusMessage(BoundedDiffStatus status) =>
        status switch
        {
            BoundedDiffStatus.LimitExceeded => DiffTooLargeMessage,
            BoundedDiffStatus.TimedOut => DiffTimedOutMessage,
            _ => null,
        };

    private async Task PublishDiffMessageAsync(
        long contextVersion,
        long diffVersion,
        long pinVersion,
        string message,
        CancellationToken token)
    {
        await _ui.InvokeAsync(() =>
        {
            if (IsDiffCurrent(contextVersion, diffVersion, pinVersion, token))
            {
                ShowDiff(message, []);
            }
        });
    }

    private Task PublishLargeDiffAsync(
        long contextVersion,
        long diffVersion,
        long pinVersion,
        string header,
        CancellationToken token) =>
        _ui.InvokeAsync(() =>
        {
            if (IsDiffCurrent(contextVersion, diffVersion, pinVersion, token))
            {
                ShowDiff(header, []);
                LargeDiff.Notice = LargeDiffState.Message;
            }
        });

    private Task<BoundedDiffResult> ReadDiffBoundedAsync(
        IReadOnlyList<FileHistoryEntry> selected,
        BlamePin? pin,
        string? path,
        string? oldPath,
        DiffWhitespace whitespace,
        PatchReadBudget budget,
        CancellationToken token)
    {
        var repoSession = _session;
        if (pin is not null)
        {
            return ReadCommitDiffBoundedAsync(pin.Commit.Sha, path, oldPath, whitespace, budget, token);
        }

        if (selected.Count == 1)
        {
            return ReadCommitDiffBoundedAsync(selected[0].Sha, path, oldPath, whitespace, budget, token);
        }

        var from = selected[1];
        var to = selected[0];
        if (_comparisonDiff is not null)
        {
            return _comparisonDiff(from.Sha, to.Sha, path, oldPath, whitespace, budget, token);
        }

        if (repoSession is null)
        {
            return Task.FromResult(new BoundedDiffResult(BoundedDiffStatus.Complete, []));
        }

        return new FileHistoryOps(repoSession.Runner).ReadComparisonDiffBoundedAsync(
            repoSession.RepoPath,
            from.Sha,
            to.Sha,
            budget,
            path,
            oldPath,
            whitespace,
            token);
    }

    private Task<BoundedDiffResult> ReadCommitDiffBoundedAsync(
        string sha,
        string? path,
        string? oldPath,
        DiffWhitespace whitespace,
        PatchReadBudget budget,
        CancellationToken token)
    {
        if (_commitDiff is not null)
        {
            return _commitDiff(sha, path, oldPath, whitespace, budget, token);
        }

        if (_session is not { } repoSession)
        {
            return Task.FromResult(new BoundedDiffResult(BoundedDiffStatus.Complete, []));
        }

        return new FileHistoryOps(repoSession.Runner).ReadCommitDiffBoundedAsync(
            repoSession.RepoPath,
            sha,
            budget,
            path,
            oldPath,
            whitespace,
            token);
    }

    private async Task<IReadOnlyList<FileChange>?> ReadChangesAsync(
        IReadOnlyList<FileHistoryEntry> selected,
        CancellationToken token)
    {
        var repoSession = _session;
        if (selected.Count == 1)
        {
            var entry = selected[0];
            if (_commitChanges is not null)
            {
                return await _commitChanges(entry.Sha, token);
            }

            if (repoSession is null)
            {
                return null;
            }

            return await repoSession.ReadCommitFileChangesAsync(entry.Sha, token);
        }

        var from = selected[1];
        var to = selected[0];
        if (_comparisonChanges is not null)
        {
            return await _comparisonChanges(from.Sha, to.Sha, token);
        }

        if (repoSession is null)
        {
            return null;
        }

        return await repoSession.ReadComparisonFileChangesAsync(from.Sha, to.Sha, token);
    }

    private static IReadOnlyList<FileChange> FilterChanges(IReadOnlyList<FileChange> changes, string folderPath)
    {
        if (folderPath.Length == 0)
        {
            return [.. changes];
        }

        var prefix = folderPath + "/";
        return changes
            .Where(change => IsUnder(change.Path, folderPath, prefix)
                || IsUnder(change.OldPath, folderPath, prefix))
            .ToArray();
    }

    private static bool IsUnder(string? path, string folderPath, string prefix) =>
        !string.IsNullOrEmpty(path)
        && (string.Equals(path, folderPath, StringComparison.Ordinal)
            || path.StartsWith(prefix, StringComparison.Ordinal));

    private static bool CanHideChange(IReadOnlyList<DiffFile> files, FileChange change)
    {
        var found = false;
        foreach (var file in files)
        {
            if (!MatchesChange(file, change))
            {
                continue;
            }

            found = true;
            if (WhitespaceDiff.CanHide(file))
            {
                return true;
            }
        }

        return !found;
    }

    private static bool MatchesChange(DiffFile file, FileChange change)
    {
        if (string.Equals(file.NewPath, change.Path, StringComparison.Ordinal)
            && (string.IsNullOrEmpty(change.OldPath)
                || string.Equals(file.OldPath, change.OldPath, StringComparison.Ordinal)))
        {
            return true;
        }

        return string.Equals(file.NewPath, change.Path, StringComparison.Ordinal)
            || string.Equals(file.OldPath, change.Path, StringComparison.Ordinal)
            || (!string.IsNullOrEmpty(change.OldPath)
                && (string.Equals(file.OldPath, change.OldPath, StringComparison.Ordinal)
                    || string.Equals(file.NewPath, change.OldPath, StringComparison.Ordinal)));
    }

    private bool IsDiffCurrent(long contextVersion, long diffVersion, long pinVersion, CancellationToken token) =>
        !token.IsCancellationRequested
        && !_disposed
        && IsOpen
        && !_suspended
        && _contextVersion == contextVersion
        && _diffVersion == diffVersion
        && (pinVersion == 0
            || (_blamePin is { } pin && pin.Version == pinVersion && IsPinCurrent(pin)));

    private void ShowDiff(
        string header,
        IReadOnlyList<DiffLine>? lines,
        string? hiddenNotice = null,
        IReadOnlyList<ImageComparison>? images = null)
    {
        StopStaleTimer();
        IsDiffOutdated = false;
        LargeDiff.Notice = null;

        // Another diff starts at its top, and empty lines move the view there.
        if (!string.Equals(DiffHeader, header, StringComparison.Ordinal))
        {
            DiffLines = null;
        }

        DiffHeader = header;
        DiffHiddenNotice = hiddenNotice;
        DiffLines = lines;
        DiffImages = images;
    }

    private void ClearDiffNow(string header)
    {
        CancellationSources.CancelAndDispose(ref _diffCancellation);
        StopStaleTimer();
        _diffVersion++;
        _diffNeedsReload = false;
        IsDiffOutdated = false;
        DiffHeader = header;
        DiffLines = null;
        DiffHiddenNotice = null;
    }

    private void SetHeaderOnly(string header)
    {
        CancellationSources.CancelAndDispose(ref _diffCancellation);
        StopStaleTimer();
        _diffVersion++;
        _diffNeedsReload = false;
        IsDiffOutdated = false;
        DiffHeader = header;
        DiffLines = null;
        DiffHiddenNotice = null;
    }

    private void ResetDiffForContext()
    {
        CancellationSources.CancelAndDispose(ref _diffCancellation);
        StopStaleTimer();
        _contextVersion++;
        _diffVersion++;
        _diffNeedsReload = false;
        IsDiffOutdated = false;
        DiffLines = null;
        DiffHiddenNotice = null;
    }

    private void StopStaleTimer()
    {
        _staleOwnerVersion++;
        _staleDiff?.Stop();
        _staleDiff = null;
    }

    private void ClearStaleLines(long owner)
    {
        if (_disposed || owner != _staleOwnerVersion)
        {
            return;
        }

        DiffLines = null;
        DiffHiddenNotice = null;
    }
}
