using Woodpile.Git.Running;
using Woodpile.Platform.Processes;

namespace Woodpile.Git.Ops;

/// <summary>
/// The content of one file from before a git command that can lose it. "git apply" deletes the file first and then
/// writes the new one. The copy is deleted only when the file is known to be good, so a crash also leaves it.
/// <see cref="DiscardCopyOps"/> lists a copy that stayed, as soon as this object is disposed.
/// </summary>
internal sealed class WorktreeFileCopy : IDisposable
{
    private readonly string _path;
    private readonly string? _folder;
    private readonly string? _linkTarget;
    private readonly bool _isFolderLink;
    private FileStream? _note;

    private WorktreeFileCopy(string path, string? folder, string? linkTarget)
    {
        _path = path;
        _folder = folder;
        _linkTarget = linkTarget;
        _isFolderLink = linkTarget is not null && Directory.Exists(path);
    }

    /// <summary>The full path of the copy. For a symbolic link it is a text file with the target. Null when there was no file.</summary>
    public string? CopyPath => _folder is null ? null : Path.Combine(_folder, Path.GetFileName(_path));

    /// <summary>Runs a git command that changes the file. After a failure the file is as before, or the error names the copy.</summary>
    /// <param name="path">Relative to the repository.</param>
    /// <param name="change">A cancel must not stop it: only a command that ended leaves a file that can be checked.</param>
    public static async Task ProtectAsync(
        GitRunner runner,
        string repoPath,
        string path,
        Func<Task> change,
        CancellationToken cancellationToken)
    {
        var gitDir = (await runner.RunAsync(
            repoPath,
            ["rev-parse", "--absolute-git-dir"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false)).StandardOutput.TrimEnd('\r', '\n');
        cancellationToken.ThrowIfCancellationRequested();
        WorktreeFileCopy opened;
        try
        {
            opened = Create(DiscardOps.ToFullPath(repoPath, path), Path.GetFullPath(gitDir), path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new DiscardException(
                $"Nothing was discarded. '{path}' could not be copied to the git folder first.\n{exception.Message}", exception);
        }

        using var copy = opened;
        try
        {
            await change().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            var state = copy.TryPutBack() ? $"Nothing was discarded. '{path}' is as it was before the discard."
                : copy.CopyPath is { } kept
                    ? $"The discard failed, and '{path}' is not as before. Its content from before the discard is in this file:\n{kept}"
                    : $"The discard failed. '{path}' was not on disk before, and now there is a file.";
            throw new DiscardException($"{state}\n{DiscardSteps.Reason(exception)}", exception);
        }

        copy.Delete();
    }

    /// <param name="gitDir">The git folder of this worktree. git never looks at the copy there.</param>
    /// <param name="relativePath">The path in the repository, for a copy that stays.</param>
    public static WorktreeFileCopy Create(string path, string gitDir, string? relativePath = null)
    {
        var linkTarget = new FileInfo(path).LinkTarget;
        if (linkTarget is null && !File.Exists(path))
        {
            return new WorktreeFileCopy(path, folder: null, linkTarget: null);
        }

        var copy = new WorktreeFileCopy(path, Path.Combine(gitDir, $"{DiscardCopyOps.FolderPrefix}{Guid.NewGuid():N}"), linkTarget);
        try
        {
            copy._note = new FileStream(copy._folder + DiscardCopyOps.NoteSuffix, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            copy._note.Write(TextEncodings.Utf8NoBom.GetBytes($"{(linkTarget is null ? "file" : "link")}\n{relativePath}"));
            copy._note.Flush();
            Directory.CreateDirectory(copy._folder!);
            if (linkTarget is null)
            {
                File.Copy(path, copy.CopyPath!);
            }
            else
            {
                File.WriteAllText(copy.CopyPath!, linkTarget, TextEncodings.Utf8NoBom);
            }

            return copy;
        }
        catch
        {
            copy.Delete();
            copy.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Brings the file back after git failed. It writes only where git left nothing or an empty file. Any other content
    /// can be the work of another program, or a part that git wrote before the disk was full.
    /// </summary>
    /// <returns>False when the file is not as before. The copy stays then.</returns>
    public bool TryPutBack()
    {
        try
        {
            if (!IsAsBefore())
            {
                PutBack();
            }

            if (!IsAsBefore())
            {
                return false;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        Delete();
        return true;
    }

    public void Delete()
    {
        if (_folder is null)
        {
            return;
        }

        try
        {
            if (File.Exists(CopyPath))
            {
                // Windows does not delete a read-only file, and the copy has the attributes of the original.
                File.SetAttributes(CopyPath, FileAttributes.Normal);
                File.Delete(CopyPath);
            }

            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder);
            }

            Dispose();
            File.Delete(_folder + DiscardCopyOps.NoteSuffix);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The file itself is good. A copy that stays in the git folder does no harm.
        }
    }

    public void Dispose()
    {
        _note?.Dispose();
        _note = null;
    }

    private bool IsAsBefore()
    {
        var linkTarget = new FileInfo(_path).LinkTarget;
        if (CopyPath is null)
        {
            return linkTarget is null && !File.Exists(_path);
        }

        if (_linkTarget is not null || linkTarget is not null)
        {
            return linkTarget == _linkTarget;
        }

        return File.Exists(_path) && HasSameBytes(_path, CopyPath);
    }

    private void PutBack()
    {
        // Never through a link: its target is another file.
        if (new FileInfo(_path).LinkTarget is not null || Directory.Exists(_path))
        {
            return;
        }

        if (CopyPath is not null && _linkTarget is null)
        {
            if (File.Exists(_path))
            {
                FillEmptyFile(CopyPath);
            }
            else
            {
                // It fails when another program creates the file at this moment.
                File.Copy(CopyPath, _path, overwrite: false);
            }

            return;
        }

        if (File.Exists(_path) && new FileInfo(_path).Length == 0)
        {
            File.Delete(_path);
        }

        if (_linkTarget is null || File.Exists(_path))
        {
            return;
        }

        if (_isFolderLink)
        {
            Directory.CreateSymbolicLink(_path, _linkTarget);
        }
        else
        {
            File.CreateSymbolicLink(_path, _linkTarget);
        }
    }

    private void FillEmptyFile(string copyPath)
    {
        using (var target = new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            if (target.Length > 0)
            {
                return;
            }

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(target.SafeFileHandle, File.GetUnixFileMode(copyPath));
            }

            using var source = File.OpenRead(copyPath);
            source.CopyTo(target);
        }

        if (OperatingSystem.IsWindows())
        {
            File.SetAttributes(_path, File.GetAttributes(copyPath));
        }
    }

    internal static bool HasSameBytes(string first, string second)
    {
        using var one = OpenShared(first);
        using var two = OpenShared(second);
        if (one.Length != two.Length)
        {
            return false;
        }

        var left = new byte[81920];
        var right = new byte[left.Length];
        while (true)
        {
            var count = one.ReadAtLeast(left, left.Length, throwOnEndOfStream: false);
            if (two.ReadAtLeast(right, right.Length, throwOnEndOfStream: false) != count
                || !left.AsSpan(0, count).SequenceEqual(right.AsSpan(0, count)))
            {
                return false;
            }

            if (count < left.Length)
            {
                return true;
            }
        }
    }

    private static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
}
