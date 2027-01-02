using System.Diagnostics;
using System.Security.Cryptography;
using Woodpile.Git.Running;
using Woodpile.Platform.Shell;
using Woodpile.Platform.Tools;

namespace Woodpile.Git.Ops;

public sealed class ExternalToolOps
{
    private static readonly TimeSpan StaleTempAge = TimeSpan.FromDays(1);
    private static readonly TimeSpan ReturnedAtOnce = TimeSpan.FromSeconds(2);
    private static readonly GitOptions ReadOptions = new() { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 };

    private readonly GitRunner _runner;
    private readonly IExternalToolLauncher _launcher;
    private readonly IEnvironment _environment;
    private readonly IFileSystem _fileSystem;
    private readonly string _tempParent;

    public ExternalToolOps(
        GitRunner runner,
        IExternalToolLauncher? launcher = null,
        IEnvironment? environment = null,
        IFileSystem? fileSystem = null,
        string? tempParent = null)
    {
        _runner = runner;
        _launcher = launcher ?? new ExternalToolLauncher();
        _environment = environment ?? new SystemEnvironment();
        _fileSystem = fileSystem ?? new SystemFileSystem();
        _tempParent = tempParent ?? Path.Combine(Path.GetTempPath(), "woodpile-tools");
    }

    /// <summary>
    /// Opens the diff of one file in the external tool and waits for the tool to exit.
    /// The tool gets read-only copies, except for the working file of an unstaged change.
    /// </summary>
    public async Task<int> DiffAsync(
        string repoPath,
        ExternalToolChoice tool,
        ExternalDiffRequest request,
        CancellationToken cancellationToken = default)
    {
        var resolved = Resolve(tool, ExternalToolKind.Diff);
        var oldPath = request.OldPath ?? request.Path;
        var tempRoot = CreateTempRoot();
        var keepFiles = false;
        try
        {
            string local;
            string remote;
            switch (request.Source)
            {
                case ExternalDiffSource.Unstaged:
                    local = await ExtractIndexAsync(repoPath, tempRoot, "local", stage: 0, request.Path, cancellationToken).ConfigureAwait(false);
                    remote = WorkingFileOrEmpty(repoPath, tempRoot, request.Path);
                    break;
                case ExternalDiffSource.Staged:
                    local = await ExtractRevisionAsync(repoPath, tempRoot, "local", "HEAD", oldPath, cancellationToken).ConfigureAwait(false);
                    remote = await ExtractIndexAsync(repoPath, tempRoot, "remote", stage: 0, request.Path, cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    local = await ExtractRevisionAsync(repoPath, tempRoot, "local", request.FromRevision!, oldPath, cancellationToken).ConfigureAwait(false);
                    remote = await ExtractRevisionAsync(repoPath, tempRoot, "remote", request.ToRevision!, request.Path, cancellationToken).ConfigureAwait(false);
                    break;
            }

            var values = new Dictionary<string, string>
            {
                [ToolArguments.Local] = local,
                [ToolArguments.Remote] = remote,
            };
            var watch = Stopwatch.StartNew();
            var exitCode = await _launcher.RunAsync(
                resolved.Program,
                ToolArguments.Expand(resolved.ArgumentTemplate, values),
                repoPath,
                cancellationToken).ConfigureAwait(false);
            keepFiles = watch.Elapsed < ReturnedAtOnce;
            return exitCode;
        }
        finally
        {
            if (!keepFiles)
            {
                DeleteTempRoot(tempRoot);
            }
        }
    }

    /// <summary>
    /// Opens a conflicted file in the merge tool and waits for the tool to exit.
    /// The tool writes its result into the working file. This method does not stage the file.
    /// </summary>
    public async Task<MergeToolResult> MergeAsync(
        string repoPath,
        ExternalToolChoice tool,
        string path,
        CancellationToken cancellationToken = default)
    {
        var resolved = Resolve(tool, ExternalToolKind.Merge);
        var merged = Path.GetFullPath(Path.Combine(repoPath, path));
        var tempRoot = CreateTempRoot();
        var keepFiles = false;
        try
        {
            var values = new Dictionary<string, string>
            {
                [ToolArguments.Base] = await ExtractIndexAsync(repoPath, tempRoot, "base", stage: 1, path, cancellationToken).ConfigureAwait(false),
                [ToolArguments.Local] = await ExtractIndexAsync(repoPath, tempRoot, "local", stage: 2, path, cancellationToken).ConfigureAwait(false),
                [ToolArguments.Remote] = await ExtractIndexAsync(repoPath, tempRoot, "remote", stage: 3, path, cancellationToken).ConfigureAwait(false),
                [ToolArguments.Merged] = merged,
            };

            var hashBefore = await HashAsync(merged, cancellationToken).ConfigureAwait(false);
            var watch = Stopwatch.StartNew();
            var exitCode = await _launcher.RunAsync(
                resolved.Program,
                ToolArguments.Expand(resolved.ArgumentTemplate, values),
                repoPath,
                cancellationToken).ConfigureAwait(false);
            keepFiles = watch.Elapsed < ReturnedAtOnce;

            var hashAfter = await HashAsync(merged, cancellationToken).ConfigureAwait(false);
            var changed = hashAfter is not null && !string.Equals(hashBefore, hashAfter, StringComparison.Ordinal);
            var hasMarkers = await new MergeOps(_runner).HasConflictMarkersAsync(repoPath, path, cancellationToken).ConfigureAwait(false);
            return new MergeToolResult(exitCode, changed, hasMarkers);
        }
        finally
        {
            if (!keepFiles)
            {
                DeleteTempRoot(tempRoot);
            }
        }
    }

    private ResolvedTool Resolve(ExternalToolChoice tool, ExternalToolKind kind) =>
        ExternalToolCatalog.Resolve(tool, kind, _environment, _fileSystem, out var error)
        ?? throw new InvalidOperationException(error);

    private async Task<string> ExtractRevisionAsync(
        string repoPath,
        string tempRoot,
        string side,
        string revision,
        string path,
        CancellationToken cancellationToken)
    {
        var sideRoot = Path.Combine(tempRoot, side);
        var target = Path.GetFullPath(Path.Combine(sideRoot, path));
        Directory.CreateDirectory(sideRoot);
        var exists = await _runner.RunAsync(repoPath, ["rev-parse", "--verify", "--quiet", $"{revision}:{path}"], ReadOptions, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (exists.ExitCode != 0)
        {
            return CreateEmptyFile(target);
        }

        await _runner.RunAsync(
            repoPath,
            [$"--work-tree={sideRoot}", "restore", $"--source={revision}", "--worktree", "--", path],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return MakeReadOnly(target);
    }

    private async Task<string> ExtractIndexAsync(
        string repoPath,
        string tempRoot,
        string side,
        int stage,
        string path,
        CancellationToken cancellationToken)
    {
        var sideRoot = Path.Combine(tempRoot, side);
        var target = Path.GetFullPath(Path.Combine(sideRoot, path));
        Directory.CreateDirectory(sideRoot);
        var exists = await _runner.RunAsync(repoPath, ["rev-parse", "--verify", "--quiet", $":{stage}:{path}"], ReadOptions, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (exists.ExitCode != 0)
        {
            return CreateEmptyFile(target);
        }

        var arguments = new List<string> { "checkout-index" };
        if (stage > 0)
        {
            arguments.Add($"--stage={stage}");
        }

        arguments.Add($"--prefix={sideRoot}{Path.DirectorySeparatorChar}");
        arguments.Add("--");
        arguments.Add(path);
        await _runner.RunAsync(repoPath, arguments, new GitOptions { BackgroundRead = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return MakeReadOnly(target);
    }

    private static string WorkingFileOrEmpty(string repoPath, string tempRoot, string path)
    {
        var full = Path.GetFullPath(Path.Combine(repoPath, path));
        return File.Exists(full) ? full : CreateEmptyFile(Path.GetFullPath(Path.Combine(tempRoot, "remote", path)));
    }

    private static string CreateEmptyFile(string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, []);
        return MakeReadOnly(target);
    }

    private static string MakeReadOnly(string target)
    {
        File.SetAttributes(target, File.GetAttributes(target) | FileAttributes.ReadOnly);
        return target;
    }

    private static async Task<string?> HashAsync(string file, CancellationToken cancellationToken)
    {
        if (!File.Exists(file))
        {
            return null;
        }

        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
    }

    private string CreateTempRoot()
    {
        DeleteStaleTempRoots();
        var root = Path.Combine(_tempParent, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private void DeleteStaleTempRoots()
    {
        if (!Directory.Exists(_tempParent))
        {
            return;
        }

        foreach (var directory in Directory.EnumerateDirectories(_tempParent))
        {
            if (DateTime.UtcNow - Directory.GetCreationTimeUtc(directory) > StaleTempAge)
            {
                DeleteTempRoot(directory);
            }
        }
    }

    private static void DeleteTempRoot(string root)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(root, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
