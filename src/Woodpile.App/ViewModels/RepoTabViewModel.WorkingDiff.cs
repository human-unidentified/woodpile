using System.Globalization;
using System.Security.Cryptography;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    private readonly WorkingDiffSelectionState _workingDiffSelection = new();
    private CancellationTokenSource? _changesDiffCancellation;
    private string _nextChangesDiffHeader = string.Empty;
    private StaleContentTimer? _staleChangesDiff;
    // Set by a second quick move, until a diff shows again. Such a run empties the pane and waits for nothing.
    private bool _isQuickChangesRun;
    private string _selectedChangesDiffKey = string.Empty;
    private string _shownChangesDiffKey = string.Empty;

    /// <summary>The Changes pane still shows the diff of another selection, under its name.</summary>
    public bool IsChangesDiffOutdated =>
        !string.Equals(_selectedChangesDiffKey, _shownChangesDiffKey, StringComparison.Ordinal);

    [ObservableProperty]
    private string _changesDiffHeader = "Select a file";

    [ObservableProperty]
    private IReadOnlyList<DiffLine>? _changesDiffLines;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShowWorkingDiffActions))]
    private bool _isMultiFileDiff;

    public bool CanShowWorkingDiffActions => !IsMultiFileDiff;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWorkingDiffHunks))]
    private IReadOnlyList<HunkItem> _workingDiffHunks = [];

    public bool HasWorkingDiffHunks => WorkingDiffHunks.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PartialStagingActionLabel))]
    [NotifyPropertyChangedFor(nameof(DiscardSelectedLinesLabel))]
    [NotifyPropertyChangedFor(nameof(PartialStagingToolTip))]
    [NotifyPropertyChangedFor(nameof(DiscardSelectedLinesToolTip))]
    [NotifyPropertyChangedFor(nameof(HasSelectedLines))]
    [NotifyPropertyChangedFor(nameof(CanApplySelectedLines))]
    [NotifyPropertyChangedFor(nameof(ShowDiscardSelectedLines))]
    [NotifyPropertyChangedFor(nameof(CanDiscardSelectedLines))]
    private int _selectedWorkingDiffLinesCount;

    public string? PartialActionsBlockedReason =>
        DisabledActionRules.PartialChangeBlockedReason(_workingDiffFile?.HasDecodingErrors == true, HidesPartOfShownDiff)
        ?? DisabledActionRules.TypeChangeBlockedReason(_workingDiffFile?.IsTypeChange == true);

    /// <summary>Why "Discard hunk" and "Discard lines" are off. Staging a part of the file stays on.</summary>
    public string? PartialDiscardBlockedReason =>
        PartialActionsBlockedReason
        ?? (_workingChange is { IsStaged: false, IsNewOnDisk: true } ? PartialChangeOps.NewFileDiscardReason : null);

    public string? LineActionsBlockedReason =>
        PartialActionsBlockedReason
        ?? DisabledActionRules.LinkLinesBlockedReason(_workingDiffFile?.IsSymbolicLink == true);

    public string? LineDiscardBlockedReason => LineActionsBlockedReason ?? PartialDiscardBlockedReason;

    public bool HasSelectedLines => SelectedWorkingDiffLinesCount > 0;

    public bool CanApplySelectedLines => HasSelectedLines && LineActionsBlockedReason is null;

    public bool ShowDiscardSelectedLines => HasSelectedLines && _workingChange is { IsStaged: false };

    public bool CanDiscardSelectedLines => ShowDiscardSelectedLines && LineDiscardBlockedReason is null;

    public string PartialStagingActionLabel => $"{PartialStagingVerb} lines ({SelectedWorkingDiffLinesCount})";

    public string PartialStagingToolTip =>
        LineActionsBlockedReason ?? $"{PartialStagingVerb} selected lines ({SelectedWorkingDiffLinesCount})";

    private string PartialStagingVerb => _workingChange?.IsStaged == true ? "Unstage" : "Stage";

    public string DiscardSelectedLinesLabel => $"Discard lines ({SelectedWorkingDiffLinesCount})";

    public string DiscardSelectedLinesToolTip =>
        LineDiscardBlockedReason ?? $"Discard selected lines ({SelectedWorkingDiffLinesCount})";

    private Task LoadWorkingDiffAsync(FileChangeItem? change) =>
        LoadWorkingDiffSelectionAsync(change is null ? [] : [change]);

    private async Task ReadWorkingDiffSelectionAsync(IReadOnlyList<FileChangeItem> changes)
    {
        if (_disposed)
        {
            return;
        }

        CancelAndDispose(ref _changesDiffCancellation);

        // The selection moves again before its diff showed. The older diff must not stay any longer.
        var wasOutdated = IsChangesDiffOutdated;
        _selectedChangesDiffKey = string.Join('\n', changes.Select(change => $"{change.IsStaged} {change.Path}"));

        // The old diff can stay on screen for a moment. No action may run on it.
        WorkingDiffHunks = [];
        _workingDiffSelection.Reset(null, []);
        SelectedWorkingDiffLinesCount = 0;
        _workingDiffFile = null;
        IsMultiFileDiff = changes.Count > 1;
        if (changes.Count == 0)
        {
            _workingChange = null;
            NotifyWorkingDiffChange();
            _isQuickChangesRun = false;
            ShowChangesDiff("Select a file", null);
            return;
        }

        if (changes.Count == 1)
        {
            _workingChange = changes[0];
            NotifyWorkingDiffChange();
            await LoadSingleWorkingDiffAsync(changes[0], wasOutdated);
            return;
        }

        _workingChange = null;
        NotifyWorkingDiffChange();
        var header = $"{changes.Count} files selected";
        KeepChangesDiffUntilReplaced(header, wasOutdated);
        var cancellation = new CancellationTokenSource();
        _changesDiffCancellation = cancellation;
        var token = cancellation.Token;
        var loading = _loadingChanges;
        try
        {
            var lines = new List<DiffLine>();
            var sources = new List<SyntaxFileSource?>();
            var totalLines = 0;
            var notShown = 0;
            for (var i = 0; i < changes.Count; i++)
            {
                if (i >= MultiFileMaxFiles || totalLines >= MultiFileMaxLines)
                {
                    notShown = changes.Count - i;
                    break;
                }

                token.ThrowIfCancellationRequested();
                var change = changes[i];
                sources.Add(null);
                var fileLines = await loading.ReadLinesAsync(
                    change, sources, () => BuildWorkingFileDiffLinesAsync(change, sources, token), token);
                if (token.IsCancellationRequested)
                {
                    return;
                }

                lines.Add(new DiffLine(DiffLineKind.FileHeader, null, null, change.DisplayPath));
                var available = MultiFileMaxLines - totalLines;
                if (fileLines.Count > available)
                {
                    lines.AddRange(fileLines.Take(available));
                    totalLines = MultiFileMaxLines;
                    notShown = changes.Count - i - 1;
                    break;
                }

                lines.AddRange(fileLines);
                totalLines += fileLines.Count;
            }

            if (notShown > 0)
            {
                lines.Add(new DiffLine(DiffLineKind.Message, null, null, $"\u2026 {notShown} more files not shown"));
            }

            token.ThrowIfCancellationRequested();
            var colored = await ColorChangesDiffAsync(header, lines, sources, token);
            token.ThrowIfCancellationRequested();
            var anyHidden = lines.Any(WhitespaceDiff.IsHiddenLine);
            ShowChangesDiff(header, colored, anyHidden ? WhitespaceDiff.SomeHiddenNotice : null);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (IsDiffReadError(exception))
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            ShowChangesDiff(UiErrors.Failed("Could not load the diff. Try again.", exception), []);
        }
    }

    private void KeepChangesDiffUntilReplaced(string header, bool wasOutdated)
    {
        _nextChangesDiffHeader = header;
        if (_isChangesRefresh)
        {
            return;
        }

        _isQuickChangesRun |= wasOutdated;
        if (_isQuickChangesRun || ChangesDiffLines is not { Count: > 0 })
        {
            // This also ends a running limit, so a click on an empty pane gets its own.
            ShowChangesDiff(header, null);
        }

        if (!_isQuickChangesRun)
        {
            StaleChangesDiff.Start();
        }
    }

    // The header and the lines always change together.
    private void ShowChangesDiff(string header, IReadOnlyList<DiffLine>? lines, string? hiddenNotice = null)
    {
        lines = TakeChangesDiff(header, lines);
        _staleChangesDiff?.Stop();
        _shownChangesDiffKey = _selectedChangesDiffKey;

        // Another diff starts at its top, and empty lines move the view there.
        if (!string.Equals(ChangesDiffHeader, header, StringComparison.Ordinal))
        {
            ChangesDiffLines = null;
        }

        ChangesDiffHeader = header;
        ChangesDiffHiddenNotice = hiddenNotice;
        ChangesDiffLines = lines;
        _isQuickChangesRun &= lines is null;
    }

    private async Task LoadSingleWorkingDiffAsync(FileChangeItem change, bool wasOutdated)
    {
        KeepChangesDiffUntilReplaced(change.DisplayPath, wasOutdated);
        var cancellation = new CancellationTokenSource();
        _changesDiffCancellation = cancellation;
        var token = cancellation.Token;
        try
        {
            await _loadingChanges.StampAsync(change, token);
            token.ThrowIfCancellationRequested();
            if (!change.IsStaged && change.Status == '?')
            {
                if (change.Path.EndsWith('/') || change.Path.EndsWith('\\'))
                {
                    ShowChangesDiff($"{change.Path} (untracked folder)", []);
                    return;
                }

                await LoadPlainTextFileAsync(change, change.Path, DiffLineKind.Added, token);
                return;
            }

            if (change.Status == 'U')
            {
                await LoadPlainTextFileAsync(
                    change,
                    $"{change.Path} (Conflict — resolve in editor)",
                    DiffLineKind.Context,
                    token);
                return;
            }

            var submoduleOps = new SubmoduleOps(Session.Runner);
            if (await submoduleOps.IsSubmoduleAsync(RepoPath, change.Path, token))
            {
                var submoduleChange = await submoduleOps.ReadChangeAsync(RepoPath, change.Path, change.IsStaged, token);
                token.ThrowIfCancellationRequested();
                var oldShort = submoduleChange.OldSha.Length >= 7 ? submoduleChange.OldSha[..7] : submoduleChange.OldSha;
                var newShort = submoduleChange.NewSha.Length >= 7 ? submoduleChange.NewSha[..7] : submoduleChange.NewSha;
                var submoduleLines = new List<DiffLine>
                {
                    new(DiffLineKind.Added, null, null, $"submodule pointer: {submoduleChange.OldSha} -> {submoduleChange.NewSha}"),
                };
                foreach (var commit in submoduleChange.Commits)
                {
                    submoduleLines.Add(new DiffLine(DiffLineKind.Added, null, null, $"  {commit}"));
                }

                ShowChangesDiff($"{change.Path} (submodule {oldShort} -> {newShort})", submoduleLines);
                return;
            }

            var (files, hidden) = await ReadWorkingFileAsync(change, token);
            token.ThrowIfCancellationRequested();
            var diffFile = DiffChoice.ForPath(files, change.Path);
            if (diffFile is null)
            {
                ShowChangesDiff($"{change.DisplayPath} (no diff)", []);
                return;
            }

            _loadingChanges.SetBlob(change, diffFile.NewBlobId);
            if (diffFile.IsBinary)
            {
                _loadingChanges.MarkBinary(change);
                var message = await FormatWorkingBinaryMessageAsync(change, diffFile, token);
                token.ThrowIfCancellationRequested();
                ShowChangesDiff(change.DisplayPath, [new DiffLine(DiffLineKind.Message, null, null, message)]);
                return;
            }

            if (hidden)
            {
                ShowChangesDiff(
                    change.DisplayPath,
                    diffFile.IsRenamed ? [WhitespaceDiff.RenamedLine(diffFile.OldPath, hidden)] : [],
                    WhitespaceDiff.NoticeFor(diffFile));
                return;
            }

            if (diffFile.IsRenamed && diffFile.Hunks.Count == 0)
            {
                var oldPath = diffFile.OldPath.Length > 0 ? diffFile.OldPath : change.OldPath ?? string.Empty;
                _workingDiffFile = diffFile;
                NotifyWorkingDiffChange();
                ShowChangesDiff(change.DisplayPath, [WhitespaceDiff.RenamedLine(oldPath, hidden)]);
                return;
            }

            var hunkItems = new List<HunkItem>(diffFile.Hunks.Count);
            for (var hunkIndex = 0; hunkIndex < diffFile.Hunks.Count; hunkIndex++)
            {
                var action = change.IsStaged ? "Unstage" : "Stage";
                hunkItems.Add(new HunkItem(hunkIndex, $"{action} hunk {hunkIndex + 1}"));
            }

            var flattened = DiffSelectionMap.Flatten(diffFile);
            var source = SyntaxFileSource.FromChange(diffFile, change.IsStaged, RepoPath);
            var lines = await ColorChangesDiffAsync(change.DisplayPath, flattened.Lines, [source], token);
            token.ThrowIfCancellationRequested();

            // Only now, with the lines: the actions must see the diff that is on screen.
            _workingDiffFile = diffFile;
            NotifyWorkingDiffChange();
            WorkingDiffHunks = hunkItems;
            _workingDiffSelection.Reset(diffFile, flattened.Map);
            SelectedWorkingDiffLinesCount = 0;
            ShowChangesDiff(change.DisplayPath, lines);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (IsDiffReadError(exception))
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            _loadingChanges.MarkFailed(change);
            ShowChangesDiff(UiErrors.Failed("Could not load the diff. Try again.", exception), []);
        }
    }

    // Another program can lock a working file, for example an editor or a build.
    private static bool IsDiffReadError(Exception exception) =>
        exception is GitException or IOException or UnauthorizedAccessException;

    /// <param name="sources">Its last entry gets the colors source of this file.</param>
    private async Task<List<DiffLine>> BuildWorkingFileDiffLinesAsync(
        FileChangeItem change,
        List<SyntaxFileSource?> sources,
        CancellationToken token)
    {
        var lines = new List<DiffLine>();
        try
        {
            if (!change.IsStaged && change.Status == '?')
            {
                if (change.Path.EndsWith('/') || change.Path.EndsWith('\\'))
                {
                    lines.Add(new DiffLine(DiffLineKind.Context, null, null, "Untracked folder"));
                    return lines;
                }

                var fullPath = Path.Combine(RepoPath, change.Path);
                if (!File.Exists(fullPath))
                {
                    lines.Add(new DiffLine(DiffLineKind.Context, null, null, "Missing file"));
                    return lines;
                }

                var info = new FileInfo(fullPath);
                if (info.Length > 1024 * 1024)
                {
                    _loadingChanges.MarkSizeOnly(change);
                    _loadingChanges.SetBlob(change, SizeStamp(info));
                    lines.Add(new DiffLine(DiffLineKind.Context, null, null, "File larger than 1 MB"));
                    return lines;
                }

                var bytes = await File.ReadAllBytesAsync(fullPath, token);
                if (bytes.AsSpan().IndexOf((byte)0) >= 0)
                {
                    _loadingChanges.MarkSizeOnly(change);
                    _loadingChanges.SetBlob(change, ContentHash(bytes));
                    lines.Add(new DiffLine(DiffLineKind.Message, null, null, "Binary file"));
                    return lines;
                }

                _loadingChanges.SetBlob(change, ContentHash(bytes));
                var text = System.Text.Encoding.UTF8.GetString(bytes);
                var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
                _loadingChanges.SetNormalizedText(change, normalized);
                var textLines = normalized.Split('\n');
                for (var i = 0; i < textLines.Length; i++)
                {
                    if (i == textLines.Length - 1 && textLines[i].Length == 0)
                    {
                        continue;
                    }

                    lines.Add(new DiffLine(DiffLineKind.Added, null, i + 1, textLines[i]));
                }

                sources[^1] = SyntaxFileSource.Untracked(RepoPath, change.Path);
                return lines;
            }

            if (change.Status == 'U')
            {
                var fullPath = Path.Combine(RepoPath, change.Path);
                if (!File.Exists(fullPath))
                {
                    lines.Add(new DiffLine(DiffLineKind.Context, null, null, "Conflict — resolve in editor (missing file)"));
                    return lines;
                }

                var info = new FileInfo(fullPath);
                if (info.Length > 1024 * 1024)
                {
                    lines.Add(new DiffLine(DiffLineKind.Context, null, null, "Conflict — file larger than 1 MB"));
                    return lines;
                }

                var bytes = await File.ReadAllBytesAsync(fullPath, token);
                if (bytes.AsSpan().IndexOf((byte)0) >= 0)
                {
                    lines.Add(new DiffLine(DiffLineKind.Message, null, null, "Binary file"));
                    return lines;
                }

                var text = System.Text.Encoding.UTF8.GetString(bytes);
                var textLines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
                for (var i = 0; i < textLines.Length; i++)
                {
                    if (i == textLines.Length - 1 && textLines[i].Length == 0)
                    {
                        continue;
                    }

                    lines.Add(new DiffLine(DiffLineKind.Context, null, null, textLines[i]));
                }

                return lines;
            }

            var submoduleOps = new SubmoduleOps(Session.Runner);
            if (await submoduleOps.IsSubmoduleAsync(RepoPath, change.Path, token))
            {
                var submoduleChange = await submoduleOps.ReadChangeAsync(RepoPath, change.Path, change.IsStaged, token);
                token.ThrowIfCancellationRequested();
                lines.Add(new DiffLine(DiffLineKind.Added, null, null, $"submodule pointer: {submoduleChange.OldSha} -> {submoduleChange.NewSha}"));
                foreach (var commit in submoduleChange.Commits)
                {
                    lines.Add(new DiffLine(DiffLineKind.Added, null, null, $"  {commit}"));
                }

                return lines;
            }

            var (files, hidden) = await ReadWorkingFileAsync(change, token);
            token.ThrowIfCancellationRequested();
            var diffFile = DiffChoice.ForPath(files, change.Path);
            if (diffFile is null)
            {
                lines.Add(new DiffLine(DiffLineKind.Context, null, null, "No diff"));
                return lines;
            }

            _loadingChanges.SetBlob(change, diffFile.NewBlobId);
            if (diffFile.IsBinary)
            {
                _loadingChanges.MarkBinary(change);
                lines.Add(new DiffLine(DiffLineKind.Message, null, null, "Binary file"));
                return lines;
            }

            if (diffFile.IsRenamed && (hidden || diffFile.Hunks.Count == 0))
            {
                var oldPath = diffFile.OldPath.Length > 0 ? diffFile.OldPath : change.OldPath ?? string.Empty;
                lines.Add(WhitespaceDiff.RenamedLine(oldPath, hidden));
            }

            if (hidden)
            {
                lines.Add(WhitespaceDiff.HiddenLine(diffFile));
                return lines;
            }

            if (diffFile.IsRenamed && diffFile.Hunks.Count == 0)
            {
                return lines;
            }

            foreach (var hunk in diffFile.Hunks)
            {
                lines.AddRange(hunk.Lines);
            }

            sources[^1] = SyntaxFileSource.FromChange(diffFile, change.IsStaged, RepoPath);
        }
        catch (Exception exception) when (IsDiffReadError(exception))
        {
            token.ThrowIfCancellationRequested();
            _loadingChanges.MarkFailed(change);
            lines.Add(new DiffLine(DiffLineKind.Context, null, null, UiErrors.Failed("Could not load the diff. Try again.", exception)));
        }

        return lines;
    }

    private Task<(IReadOnlyList<DiffFile> Files, bool Hidden)> ReadWorkingFileAsync(FileChangeItem change, CancellationToken token) =>
        WhitespaceDiff.ReadAsync(_diffWhitespace, whitespace => Session.ReadWorkingDiffAsync(
            change.Path, change.IsStaged, change.OldPath, whitespace, token));

    private async Task LoadPlainTextFileAsync(
        FileChangeItem change,
        string header,
        DiffLineKind lineKind,
        CancellationToken token)
    {
        var path = change.Path;
        var fullPath = Path.Combine(RepoPath, path);
        if (!File.Exists(fullPath))
        {
            ShowChangesDiff($"{path} (missing)", []);
            return;
        }

        var info = new FileInfo(fullPath);
        if (info.Length > 1024 * 1024)
        {
            _loadingChanges.MarkSizeOnly(change);
            _loadingChanges.SetBlob(change, SizeStamp(info));
            ShowChangesDiff($"{path} (file larger than 1 MB)", []);
            return;
        }

        var bytes = await File.ReadAllBytesAsync(fullPath, token);
        token.ThrowIfCancellationRequested();
        if (bytes.AsSpan().IndexOf((byte)0) >= 0)
        {
            _loadingChanges.MarkSizeOnly(change);
            _loadingChanges.SetBlob(change, ContentHash(bytes));
            ShowChangesDiff(path, [new DiffLine(DiffLineKind.Message, null, null, FormatBinarySize(info.Length))]);
            return;
        }

        _loadingChanges.SetBlob(change, ContentHash(bytes));

        var text = System.Text.Encoding.UTF8.GetString(bytes);
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        _loadingChanges.SetNormalizedText(change, normalized);
        var lines = normalized.Split('\n');
        var diffLines = new List<DiffLine>(lines.Length);
        for (var i = 0; i < lines.Length; i++)
        {
            if (i == lines.Length - 1 && lines[i].Length == 0)
            {
                continue;
            }

            diffLines.Add(lineKind == DiffLineKind.Added
                ? new DiffLine(DiffLineKind.Added, null, i + 1, lines[i])
                : new DiffLine(DiffLineKind.Context, null, null, lines[i]));
        }

        IReadOnlyList<SyntaxFileSource?> sources = [SyntaxFileSource.Untracked(RepoPath, path)];
        var shown = lineKind == DiffLineKind.Added
            ? await ColorChangesDiffAsync(header, diffLines, sources, token)
            : diffLines;
        token.ThrowIfCancellationRequested();
        ShowChangesDiff(header, shown);
    }

    public void SetWorkingDiffSelection(IReadOnlyList<int> flatIndexes)
    {
        SelectedWorkingDiffLinesCount = _workingDiffSelection.Select(flatIndexes, _workingDiffFile);
    }

    /// <returns>The new diff when its lines are the same as the shown ones, else null.</returns>
    private async Task<DiffFile?> ReadSameWorkingDiffAsync(FileChangeItem change, DiffFile shown, CancellationToken token)
    {
        try
        {
            var files = await Session.ReadWorkingDiffAsync(change.Path, change.IsStaged, change.OldPath, _diffWhitespace, token);
            return DiffChoice.ForPath(files, change.Path) is { } fresh && shown.HasSameContent(fresh) ? fresh : null;
        }
        catch (GitException)
        {
            return null;
        }
    }

    public void ClearWorkingDiffSelection()
    {
        _workingDiffSelection.ClearSelection();
        SelectedWorkingDiffLinesCount = 0;
    }

    private IReadOnlyList<(int HunkIndex, IReadOnlySet<int> LineIndexes)> GetSelectedWorkingDiffGroups()
        => _workingDiffSelection.GetGroups(_workingDiffFile);

    private void NotifyWorkingDiffChange()
    {
        OnPropertyChanged(nameof(PartialStagingActionLabel));
        OnPropertyChanged(nameof(PartialStagingToolTip));
        OnPropertyChanged(nameof(DiscardSelectedLinesToolTip));
        OnPropertyChanged(nameof(PartialActionsBlockedReason));
        OnPropertyChanged(nameof(PartialDiscardBlockedReason));
        OnPropertyChanged(nameof(LineActionsBlockedReason));
        OnPropertyChanged(nameof(LineDiscardBlockedReason));
        OnPropertyChanged(nameof(CanApplySelectedLines));
        OnPropertyChanged(nameof(ShowDiscardSelectedLines));
        OnPropertyChanged(nameof(CanDiscardSelectedLines));
    }

    private async Task<string> FormatWorkingBinaryMessageAsync(
        FileChangeItem change,
        DiffFile diffFile,
        CancellationToken cancellationToken)
    {
        long? size = null;
        var newPath = diffFile.NewPath.Length > 0 ? diffFile.NewPath : change.Path;
        var oldPath = diffFile.OldPath.Length > 0 ? diffFile.OldPath : change.OldPath ?? change.Path;
        if (change.IsStaged)
        {
            size = await TryReadBlobSizeAsync($":{newPath}", cancellationToken);
            if (size is null && diffFile.IsDeletedFile)
            {
                size = await TryReadBlobSizeAsync($"HEAD:{oldPath}", cancellationToken);
            }
        }
        else
        {
            var fullPath = ToFullPath(change.Path);
            if (File.Exists(fullPath))
            {
                size = new FileInfo(fullPath).Length;
            }
            else if (change.Status == 'D')
            {
                size = await TryReadBlobSizeAsync($":{oldPath}", cancellationToken);
            }
        }

        return FormatBinarySize(size);
    }

    private static string FormatBinarySize(long? size) =>
        size is { } bytes ? $"Binary file, {bytes} bytes" : "Binary file";

    // A new file has no git blob id. Its content hash plays that part, so a reload with the same
    // shown lines still tells about a change that the lines do not show.
    private static string ContentHash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    // A file over the pane limit is not read. Its size and time stand for its content.
    private static string SizeStamp(FileInfo info) => $"{info.Length}:{info.LastWriteTimeUtc.Ticks}";

    private async Task<long?> TryReadBlobSizeAsync(string objectName, CancellationToken cancellationToken)
    {
        var result = await Session.Runner.RunAsync(
            RepoPath,
            ["cat-file", "-s", objectName],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken);
        if (result.ExitCode != 0)
        {
            return null;
        }

        return long.TryParse(
            result.StandardOutput.Trim(),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var size)
            ? size
            : null;
    }
}
