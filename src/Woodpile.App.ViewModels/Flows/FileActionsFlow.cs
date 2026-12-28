using System.ComponentModel;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Shell;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>
/// The safe Open, Save as, Open in editor, Show in folder and copy actions of a file selection. A snapshot is
/// captured by the caller before any dialog or wait, so a later selection change never changes the file bytes.
/// </summary>
// No ConfigureAwait(false): dialogs and the shell run on the UI thread.
public sealed class FileActionsFlow
{
    private const string OpenTitle = "Open file";
    private const string SaveTitle = "Save file";
    private const string ReplaceTitle = "Replace file";
    private const string ChangedWhileSavingMessage =
        "The destination file changed while saving. Nothing was written. Check the file and try again.";
    private const string ExecutableQuestionDetail =
        "The system shell may run this file when it opens, or its file type may not be safe. Only open files you trust.";

    private readonly IDialogs _dialogs;
    private readonly IPlatformShell _shell;
    private readonly OpenedCopyStore _copies;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Action<string, Exception>? _log;
    private readonly Action<string>? _reportStatus;
    private readonly Func<string, CancellationToken, Task>? _beforePublish;
    private readonly Func<string, CancellationToken, Task>? _beforeMove;
    private readonly Action<DateTimeOffset>? _cleanup;
    private readonly StringComparison _pathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public FileActionsFlow(
        IDialogs dialogs,
        IPlatformShell shell,
        OpenedCopyStore copies,
        Func<DateTimeOffset>? clock = null,
        Action<string, Exception>? logCritical = null,
        Action<string>? reportStatus = null)
        : this(dialogs, shell, copies, clock, logCritical, reportStatus, beforePublish: null, cleanup: null)
    {
    }

    internal FileActionsFlow(
        IDialogs dialogs,
        IPlatformShell shell,
        OpenedCopyStore copies,
        Func<DateTimeOffset>? clock,
        Action<string, Exception>? logCritical,
        Action<string>? reportStatus,
        Func<string, CancellationToken, Task>? beforePublish,
        Action<DateTimeOffset>? cleanup,
        Func<string, CancellationToken, Task>? beforeMove = null)
    {
        _dialogs = dialogs;
        _shell = shell;
        _copies = copies;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _log = logCritical;
        _reportStatus = reportStatus;
        _beforePublish = beforePublish;
        _beforeMove = beforeMove;
        _cleanup = cleanup;
    }

    /// <summary>Opens a temporary copy of the historical blob. The working tree is never read or changed.</summary>
    public async Task OpenHistoricalAsync(RepoSession session, RepositoryFileSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var blocked = snapshot.IsWorkingCopy
            ? "Open a historical file from a commit or from Browse files."
            : DisabledActionRules.OpenSnapshotBlockedReason(snapshot);
        if (blocked is not null)
        {
            await FailAsync(OpenTitle, blocked, null);
            return;
        }

        string? folder = null;
        string? copyPath = null;
        string? openObjectId = null;
        OpenedCopyFile? created = null;
        OpenedCopyLease? lease = null;
        FileStream? payloadStream = null;
        var keepCopy = false;
        try
        {
            folder = _copies.CreateCopyFolder();
            lease = _copies.TrackPending(folder);
            var safeName = SafeFileName.FromGitPath(snapshot.Path);
            payloadStream = _copies.OpenNewPayload(folder, safeName, out copyPath);
            if (!FileSystemIdentity.TryGetHandleInfo(payloadStream.SafeFileHandle, out var openInfo)
                || !openInfo.IsRegular)
            {
                throw new IOException("The opened copy is not a regular file.");
            }

            openObjectId = openInfo.ObjectId;
            var ops = new RepoTreeOps(session.Runner);
            await ops.WriteBlobToStreamAsync(snapshot.RepoPath, snapshot.Oid, payloadStream, cancellationToken);
            await payloadStream.FlushAsync(cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            var payloadIdentity = await FileContentIdentity.FromOpenStreamAsync(payloadStream, cancellationToken);
            await payloadStream.DisposeAsync();
            payloadStream = null;
            created = _copies.TrackPayload(folder, copyPath, payloadIdentity);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            try
            {
                created = await _copies.WriteMetadataAsync(created, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _log?.Invoke("Open file: write copy metadata", exception);
            }

            if (snapshot.IsExecutableMode || ExecutableFileRule.IsPotentiallyExecutable(copyPath))
            {
                var confirmed = await _dialogs.ConfirmAsync(new ConfirmRequest(
                    OpenTitle,
                    $"Open {safeName}?",
                    ExecutableQuestionDetail,
                    "Open",
                    Dangerous: true));
                if (!confirmed || cancellationToken.IsCancellationRequested)
                {
                    return;
                }
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            // Revalidate the payload content and identity after the confirmation, then check the launch path
            // synchronously immediately before OpenFile with no awaits in between.
            var currentPayload = await FileContentIdentity.ReadAsync(copyPath, cancellationToken);
            if (!FileContentIdentity.Matches(created.Payload, currentPayload)
                || !_copies.IsPayloadUnchangedForLaunch(created))
            {
                await FailAsync(OpenTitle, "The opened copy changed before it could be opened. Try again.", null);
                return;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            _shell.OpenFile(copyPath);
            keepCopy = true;
            lease.MarkLaunched(_clock());
            _reportStatus?.Invoke($"Opened a copy of {snapshot.Path}.");
            RunCleanup();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            await ShowFailureAsync(OpenTitle, "Could not open the file. Try again.", exception);
        }
        finally
        {
            if (payloadStream is not null)
            {
                await payloadStream.DisposeAsync();
            }

            if (!keepCopy)
            {
                if (created is not null)
                {
                    await _copies.RemoveCreatedFilesAsync(created);
                }
                else if (folder is not null && copyPath is not null && openObjectId is not null)
                {
                    _copies.RemoveCreatedPayloadByObjectId(folder, copyPath, openObjectId);
                }
                else if (folder is not null)
                {
                    _copies.RemoveEmptyCreatedFolders(folder);
                }
            }

            lease?.Dispose();
        }
    }

    /// <summary>Opens the existing working file with the system default program.</summary>
    public async Task OpenWorkingAsync(
        string repoPath,
        string gitPath,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var check = RepositoryPathSafety.CheckWorkingFile(repoPath, gitPath);
        if (!check.IsSafe || check.FullPath is null)
        {
            await FailAsync(OpenTitle, check.Reason ?? RepositoryPathSafety.MissingFileReason, null);
            return;
        }

        try
        {
            if (ExecutableFileRule.IsPotentiallyExecutable(check.FullPath))
            {
                var confirmed = await _dialogs.ConfirmAsync(new ConfirmRequest(
                    OpenTitle,
                    $"Open {Path.GetFileName(check.FullPath)}?",
                    ExecutableQuestionDetail,
                    "Open",
                    Dangerous: true));
                if (!confirmed || cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                var recheck = RepositoryPathSafety.CheckWorkingFile(repoPath, gitPath);
                if (!recheck.IsSafe || recheck.FullPath is null
                    || !string.Equals(recheck.FullPath, check.FullPath, _pathComparison))
                {
                    await FailAsync(OpenTitle, recheck.Reason ?? "The file changed before it could be opened.", null);
                    return;
                }

                check = recheck;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            _shell.OpenFile(check.FullPath);
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            await ShowFailureAsync(OpenTitle, "Could not open the file. Try again.", exception);
        }
    }

    /// <summary>Opens the working file in the editor. Only a file of the current HEAD can be opened from a commit.</summary>
    public async Task OpenInEditorAsync(
        RepoSession session,
        string? editorCommand,
        RepositoryFileSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var title = PlatformText.OpenInEditor(editorCommand);
        if (snapshot.IsWorkingCopy)
        {
            var working = RepositoryPathSafety.CheckWorkingFile(snapshot.RepoPath, snapshot.Path);
            if (!working.IsSafe || working.FullPath is null)
            {
                await FailAsync(title, working.Reason ?? RepositoryPathSafety.MissingFileReason, null);
                return;
            }

            _shell.OpenInEditor(editorCommand, working.FullPath);
            return;
        }

        var firstCheck = RepositoryPathSafety.CheckWorkingFile(snapshot.RepoPath, snapshot.Path);
        var blocked = DisabledActionRules.OpenInEditorBlockedReason(snapshot, snapshot.CommitSha, firstCheck);
        if (blocked is not null)
        {
            await FailAsync(title, blocked, null);
            return;
        }

        HeadInfo head;
        try
        {
            head = await session.ReadHeadAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            await ShowFailureAsync(title, "Could not check the current HEAD. Try again.", exception);
            return;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        if (!string.Equals(head.Sha, snapshot.CommitSha, StringComparison.Ordinal))
        {
            await FailAsync(
                title,
                "This file is from a commit that is not the current HEAD. Use Changes to open the working file.",
                null);
            return;
        }

        // Check the path again after the await and just before the shell starts.
        var recheck = RepositoryPathSafety.CheckWorkingFile(snapshot.RepoPath, snapshot.Path);
        if (!recheck.IsSafe || recheck.FullPath is null
            || !string.Equals(recheck.FullPath, firstCheck.FullPath, _pathComparison))
        {
            await FailAsync(title, recheck.Reason ?? "The working file changed before it could be opened.", null);
            return;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        try
        {
            _shell.OpenInEditor(editorCommand, recheck.FullPath);
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            await ShowFailureAsync(title, "Could not open the working file in the editor. Try again.", exception);
        }
    }

    public async Task ShowInFolderAsync(
        string repoPath,
        string gitPath,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var check = RepositoryPathSafety.CheckWorkingFile(repoPath, gitPath);
        if (!check.IsSafe || check.FullPath is null)
        {
            await FailAsync(PlatformText.ShowInFolder, check.Reason ?? RepositoryPathSafety.MissingFileReason, null);
            return;
        }

        var folder = Path.GetDirectoryName(check.FullPath);
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
        {
            await FailAsync(PlatformText.ShowInFolder, "The folder does not exist in the working tree.", null);
            return;
        }

        try
        {
            _shell.OpenFolder(folder);
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            await ShowFailureAsync(PlatformText.ShowInFolder, "Could not open the folder. Try again.", exception);
        }
    }

    /// <summary>Asks for a destination and publishes the exact blob bytes with the overwrite and race rules.</summary>
    public async Task SaveAsAsync(
        RepoSession session,
        RepositoryFileSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var blocked = snapshot.IsWorkingCopy
            ? "Save as is only available for a file in a commit."
            : DisabledActionRules.SaveAsBlockedReason(snapshot);
        if (blocked is not null)
        {
            await FailAsync(SaveTitle, blocked, null);
            return;
        }

        var suggested = SafeFileName.FromGitPath(snapshot.Path);
        string? picked;
        try
        {
            picked = await _dialogs.PickSaveFileAsync(new SaveFileDialogRequest("Save file as", suggested));
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            await ShowFailureAsync(SaveTitle, "Could not open the save dialog. Try again.", exception);
            return;
        }

        if (picked is null || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var target = RepositoryPathSafety.CheckSaveTarget(picked);
        if (!target.IsValid || target.FullPath is null)
        {
            await FailAsync(SaveTitle, target.Reason ?? "The destination path is not valid.", null);
            return;
        }

        var fullPath = target.FullPath;
        var existedAtConfirm = target.Exists;
        FileContentIdentity? confirmedState = null;
        if (existedAtConfirm)
        {
            confirmedState = await TryReadExistingStateAsync(fullPath, cancellationToken);
            if (confirmedState is null)
            {
                await FailAsync(SaveTitle, "Could not read the destination file. Nothing was written. Try again.", null);
                return;
            }

            if (!await ConfirmReplaceAsync(fullPath) || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            var afterDialog = await TryReadExistingStateAsync(fullPath, cancellationToken);
            if (afterDialog is null || !FileContentIdentity.Matches(confirmedState, afterDialog))
            {
                await FailAsync(SaveTitle, ChangedWhileSavingMessage, null);
                return;
            }

            confirmedState = afterDialog;
        }

        var beforeStaging = RepositoryPathSafety.CheckSaveTarget(fullPath);
        if (!beforeStaging.IsValid || beforeStaging.FullPath is null)
        {
            await FailAsync(SaveTitle, beforeStaging.Reason ?? "The destination folder is not available. Nothing was saved.", null);
            return;
        }

        if (existedAtConfirm)
        {
            if (confirmedState?.ObjectId is null || beforeStaging.Exists is false
                || !FileSystemIdentity.TryGetPathRegularInfo(fullPath, out var quickTarget)
                || !string.Equals(quickTarget.ObjectId, confirmedState.ObjectId, StringComparison.Ordinal)
                || quickTarget.Length != confirmedState.Length
                || quickTarget.LastWriteUtc != confirmedState.LastWriteTimeUtc
                || quickTarget.CreationUtc != confirmedState.CreationTimeUtc)
            {
                await FailAsync(SaveTitle, ChangedWhileSavingMessage, null);
                return;
            }
        }

        var directory = Path.GetDirectoryName(fullPath)
            ?? throw new IOException("The destination folder is missing.");
        var destinationPin = FileSystemIdentity.OpenDirectoryPin(directory, out var directoryObjectId);
        if (destinationPin is null)
        {
            await FailAsync(SaveTitle, "Could not verify the destination folder. Nothing was saved.", null);
            return;
        }

        string? stagingPath = null;
        string? stagingObjectId = null;
        FileContentIdentity? stagedState = null;
        FileStream? stagingStream = null;
        var saved = false;
        try
        {
            if (!RepositoryPathSafety.CheckExistingDirectory(directory).IsSafe
                || !FileSystemIdentity.TryGetDirectoryObjectId(directory, out var pinnedDirectory)
                || !string.Equals(pinnedDirectory, directoryObjectId, StringComparison.Ordinal))
            {
                throw new IOException("The destination folder changed while saving.");
            }

            stagingPath = Path.Combine(directory, $".wp-{Guid.NewGuid():N}.tmp");
            stagingStream = new FileStream(
                stagingPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, 81920, useAsync: true);
            if (!FileSystemIdentity.TryGetHandleInfo(stagingStream.SafeFileHandle, out var openStaging)
                || !openStaging.IsRegular)
            {
                throw new IOException("The staging file is not a regular file.");
            }

            stagingObjectId = openStaging.ObjectId;
            var stagedOpenCheck = RepositoryPathSafety.CheckSaveTarget(stagingPath);
            if (!stagedOpenCheck.IsValid || !stagedOpenCheck.Exists
                || !FileSystemIdentity.TryGetPathRegularInfo(stagingPath, out var stagedPathInfo)
                || !string.Equals(stagedPathInfo.ObjectId, stagingObjectId, StringComparison.Ordinal)
                || !FileSystemIdentity.TryGetDirectoryObjectId(directory, out var stillDirectory)
                || !string.Equals(stillDirectory, directoryObjectId, StringComparison.Ordinal))
            {
                throw new IOException("The destination folder changed while saving.");
            }

            var ops = new RepoTreeOps(session.Runner);
            await ops.WriteBlobToStreamAsync(snapshot.RepoPath, snapshot.Oid, stagingStream, cancellationToken);
            await stagingStream.FlushAsync(cancellationToken);
            stagedState = await FileContentIdentity.FromOpenStreamAsync(stagingStream, cancellationToken);
            if (stagedState.ObjectId is null
                || !string.Equals(stagedState.ObjectId, stagingObjectId, StringComparison.Ordinal))
            {
                throw new IOException("The staging file changed while it was written.");
            }

            await stagingStream.DisposeAsync();
            stagingStream = null;
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (_beforePublish is not null)
            {
                await _beforePublish(stagingPath, cancellationToken);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            while (true)
            {
                if (stagingPath is null || stagingObjectId is null || stagedState is null)
                {
                    return;
                }

                var current = RepositoryPathSafety.CheckSaveTarget(fullPath);
                if (!current.IsValid)
                {
                    await FailAsync(SaveTitle, current.Reason ?? "The destination is not available. Nothing was saved.", null);
                    return;
                }

                if (!existedAtConfirm)
                {
                    if (current.Exists)
                    {
                        var beforeAsk = await TryReadExistingStateAsync(fullPath, cancellationToken);
                        if (beforeAsk is null)
                        {
                            await FailAsync(SaveTitle, ChangedWhileSavingMessage, null);
                            return;
                        }

                        if (!await ConfirmReplaceAsync(fullPath) || cancellationToken.IsCancellationRequested)
                        {
                            return;
                        }

                        if (cancellationToken.IsCancellationRequested)
                        {
                            return;
                        }

                        var afterAsk = await TryReadExistingStateAsync(fullPath, cancellationToken);
                        if (afterAsk is null || !FileContentIdentity.Matches(beforeAsk, afterAsk))
                        {
                            await FailAsync(SaveTitle, ChangedWhileSavingMessage, null);
                            return;
                        }

                        existedAtConfirm = true;
                        confirmedState = afterAsk;
                        continue;
                    }
                }
                else if (!current.Exists || confirmedState is null)
                {
                    await FailAsync(SaveTitle, ChangedWhileSavingMessage, null);
                    return;
                }

                if (_beforeMove is not null)
                {
                    await _beforeMove(stagingPath, cancellationToken);
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }
                }

                // Verify staging first (the only await before the final target verification).
                var stagedNow = await FileContentIdentity.ReadAsync(stagingPath, cancellationToken);
                if (!FileContentIdentity.Matches(stagedState, stagedNow)
                    || !string.Equals(stagedNow.ObjectId, stagingObjectId, StringComparison.Ordinal))
                {
                    await FailAsync(SaveTitle, "The saved copy changed before it could be written. Nothing was overwritten. Try again.", null);
                    return;
                }

                // The final target content verification is the last await before publishing.
                if (existedAtConfirm)
                {
                    var finalTargetState = await TryReadExistingStateAsync(fullPath, cancellationToken);
                    if (finalTargetState is null || confirmedState is null
                        || !FileContentIdentity.Matches(confirmedState, finalTargetState))
                    {
                        await FailAsync(SaveTitle, ChangedWhileSavingMessage, null);
                        return;
                    }
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                // No awaits from here to the publish. Verify the pinned directory, target and staging synchronously.
                var finalCheck = RepositoryPathSafety.CheckSaveTarget(fullPath);
                if (!finalCheck.IsValid)
                {
                    await FailAsync(SaveTitle, finalCheck.Reason ?? "The destination is not available. Nothing was saved.", null);
                    return;
                }

                if (!RepositoryPathSafety.CheckExistingDirectory(directory).IsSafe
                    || !FileSystemIdentity.TryGetDirectoryObjectId(directory, out var finalDirectory)
                    || !string.Equals(finalDirectory, directoryObjectId, StringComparison.Ordinal))
                {
                    await FailAsync(SaveTitle, "The destination folder changed while saving. Nothing was written. Try again.", null);
                    return;
                }

                if (existedAtConfirm)
                {
                    if (confirmedState?.ObjectId is null || !finalCheck.Exists
                        || !FileSystemIdentity.TryGetPathRegularInfo(fullPath, out var finalTarget)
                        || !string.Equals(finalTarget.ObjectId, confirmedState.ObjectId, StringComparison.Ordinal)
                        || finalTarget.Length != confirmedState.Length
                        || finalTarget.LastWriteUtc != confirmedState.LastWriteTimeUtc
                        || finalTarget.CreationUtc != confirmedState.CreationTimeUtc)
                    {
                        await FailAsync(SaveTitle, ChangedWhileSavingMessage, null);
                        return;
                    }
                }
                else if (finalCheck.Exists)
                {
                    continue;
                }

                var finalStaging = RepositoryPathSafety.CheckSaveTarget(stagingPath);
                if (!finalStaging.IsValid || !finalStaging.Exists
                    || !FileSystemIdentity.TryGetPathRegularInfo(stagingPath, out var finalStagingInfo)
                    || !string.Equals(finalStagingInfo.ObjectId, stagingObjectId, StringComparison.Ordinal)
                    || finalStagingInfo.Length != stagedState.Length
                    || finalStagingInfo.LastWriteUtc != stagedState.LastWriteTimeUtc
                    || finalStagingInfo.CreationUtc != stagedState.CreationTimeUtc)
                {
                    await FailAsync(SaveTitle, "The saved copy changed before it could be written. Nothing was overwritten. Try again.", null);
                    return;
                }

                try
                {
                    // The target and staging file were verified without an await immediately above. A change
                    // between this synchronous check and the rename is still possible; no stronger guarantee
                    // is claimed here.
                    if (existedAtConfirm)
                    {
                        File.Move(stagingPath, fullPath, overwrite: true);
                    }
                    else
                    {
                        File.Move(stagingPath, fullPath, overwrite: false);
                    }

                    saved = true;
                    stagingPath = null;
                    stagingObjectId = null;
                    stagedState = null;
                    break;
                }
                catch (IOException) when (!existedAtConfirm
                    && (File.Exists(fullPath) || Directory.Exists(fullPath) || RepositoryPathSafety.IsLinkTarget(fullPath)))
                {
                    continue;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception)
                {
                    await CleanupStagingAsync();
                    await ShowFailureAsync(SaveTitle, "Could not save the file. Nothing was overwritten. Try again.", exception);
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            await CleanupStagingAsync();
            await ShowFailureAsync(SaveTitle, "Could not save the file. Nothing was overwritten. Try again.", exception);
        }
        finally
        {
            if (stagingStream is not null)
            {
                await stagingStream.DisposeAsync();
            }

            await CleanupStagingAsync();
            destinationPin.Dispose();
        }

        if (saved)
        {
            _reportStatus?.Invoke($"Saved {fullPath}");
        }

        async Task CleanupStagingAsync()
        {
            var path = stagingPath;
            var objectId = stagingObjectId;
            if (path is null || objectId is null || saved)
            {
                return;
            }

            try
            {
                var check = RepositoryPathSafety.CheckSaveTarget(path);
                if (!check.IsValid || !check.Exists)
                {
                    return;
                }

                if (!FileSystemIdentity.TryGetPathRegularInfo(path, out var info)
                    || !string.Equals(info.ObjectId, objectId, StringComparison.Ordinal))
                {
                    return;
                }

                FileContentIdentity current;
                try
                {
                    current = await FileContentIdentity.ReadAsync(path, CancellationToken.None);
                }
                catch (Exception exception) when (IsExpected(exception))
                {
                    return;
                }

                if (!string.Equals(current.ObjectId, objectId, StringComparison.Ordinal))
                {
                    return;
                }

                if (stagedState is not null && !FileContentIdentity.Matches(stagedState, current))
                {
                    return;
                }

                var after = RepositoryPathSafety.CheckSaveTarget(path);
                if (!after.IsValid || !after.Exists
                    || !FileSystemIdentity.TryGetPathRegularInfo(path, out var again)
                    || !string.Equals(again.ObjectId, objectId, StringComparison.Ordinal))
                {
                    return;
                }

                File.Delete(path);
                stagingPath = null;
                stagingObjectId = null;
            }
            catch (Exception exception) when (IsExpected(exception) || exception is OperationCanceledException)
            {
            }
        }
    }

    private async Task<FileContentIdentity?> TryReadExistingStateAsync(string fullPath, CancellationToken cancellationToken)
    {
        try
        {
            var check = RepositoryPathSafety.CheckSaveTarget(fullPath);
            if (!check.IsValid || !check.Exists || check.Identity is null)
            {
                return null;
            }

            var state = await FileContentIdentity.ReadAsync(fullPath, cancellationToken);
            var after = RepositoryPathSafety.CheckSaveTarget(fullPath);
            if (!after.IsValid || !after.Exists || after.Identity is null)
            {
                return null;
            }

            return after.Identity.Length == state.Length
                && after.Identity.LastWriteTimeUtc == state.LastWriteTimeUtc
                && after.Identity.CreationTimeUtc == state.CreationTimeUtc
                ? state
                : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            return null;
        }
    }

    private Task<bool> ConfirmReplaceAsync(string fullPath) =>
        _dialogs.ConfirmAsync(new ConfirmRequest(
            ReplaceTitle,
            $"Replace {fullPath}?",
            "The file already exists. Its contents will be replaced.",
            "Replace",
            Dangerous: true));

    private void RunCleanup()
    {
        try
        {
            if (_cleanup is not null)
            {
                _cleanup(_clock());
            }
            else
            {
                _copies.ScheduleCleanup(_clock(), exception => _log?.Invoke("Open file: clean up copies", exception));
            }
        }
        catch (Exception exception)
        {
            _log?.Invoke("Open file: clean up copies", exception);
        }
    }

    private Task FailAsync(string title, string message, Exception? exception)
    {
        if (exception is not null)
        {
            _log?.Invoke(title, exception);
        }

        return _dialogs.ShowErrorAsync(title, message);
    }

    private Task ShowFailureAsync(string title, string message, Exception exception)
    {
        _log?.Invoke(title, exception);
        return _dialogs.ShowErrorAsync(title, message);
    }

    private static bool IsExpected(Exception exception) =>
        exception is GitException or IOException or UnauthorizedAccessException or Win32Exception
            or InvalidOperationException or ArgumentException or NotSupportedException
            or System.Security.SecurityException;
}
