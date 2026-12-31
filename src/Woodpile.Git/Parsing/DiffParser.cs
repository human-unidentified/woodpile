using System.Globalization;
using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Running;
using Woodpile.Platform.Processes;

namespace Woodpile.Git.Parsing;

public sealed class DiffParser
{
    /// <summary>The limit of one file for the views. A larger diff is read only when the user asks for it.</summary>
    public const int MaxFileDiffBytes = 4 * 1024 * 1024;

    private readonly GitRunner _runner;

    public DiffParser(GitRunner runner)
    {
        _runner = runner;
    }

    public Task<IReadOnlyList<DiffFile>> ReadCommitDiffAsync(
        string repoPath,
        string sha,
        string? path = null,
        string? oldPath = null,
        DiffWhitespace whitespace = DiffWhitespace.Exact,
        int? maxFileBytes = null,
        CancellationToken cancellationToken = default) =>
        ReadCommitDiffAsync(repoPath, sha, BuildPathFilter(path, oldPath), whitespace, maxFileBytes, cancellationToken);

    public Task<IReadOnlyList<DiffFile>> ReadCommitDiffAsync(
        string repoPath,
        string sha,
        IReadOnlyList<string> paths,
        DiffWhitespace whitespace = DiffWhitespace.Exact,
        int? maxFileBytes = null,
        CancellationToken cancellationToken = default)
    {
        List<string> arguments =
        [
            "show",
            "--no-show-signature",
            "--encoding=UTF-8",
            "--format=",
            "--patch",
            .. DiffArgs.Patch,
            .. DiffArgs.Whitespace(whitespace),
            "--diff-merges=first-parent",
            "-M",
            sha,
        ];

        AddPathFilters(arguments, paths);
        return ReadFilesAsync(repoPath, arguments, whitespace, maxFileBytes, cancellationToken);
    }

    public Task<BoundedDiffResult> ReadCommitDiffBoundedAsync(
        string repoPath,
        string sha,
        PatchReadBudget budget,
        string? path = null,
        string? oldPath = null,
        DiffWhitespace whitespace = DiffWhitespace.Exact,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(budget);
        List<string> arguments =
        [
            "show",
            "--no-show-signature",
            "--encoding=UTF-8",
            "--format=",
            "--patch",
            .. DiffArgs.Patch,
            .. DiffArgs.Whitespace(whitespace),
            "--diff-merges=first-parent",
            "-M",
            sha,
        ];

        AddPathFilters(arguments, BuildPathFilter(path, oldPath));
        return ReadBoundedAsync(repoPath, arguments, budget, whitespace, cancellationToken);
    }

    public Task<IReadOnlyList<DiffFile>> ReadWorkingDiffAsync(
        string repoPath,
        string? path = null,
        bool staged = false,
        string? oldPath = null,
        DiffWhitespace whitespace = DiffWhitespace.Exact,
        int? maxFileBytes = null,
        CancellationToken cancellationToken = default) =>
        ReadWorkingDiffAsync(repoPath, BuildPathFilter(path, oldPath), staged, whitespace, maxFileBytes, cancellationToken);

    public Task<IReadOnlyList<DiffFile>> ReadWorkingDiffAsync(
        string repoPath,
        IReadOnlyList<string> paths,
        bool staged,
        DiffWhitespace whitespace,
        int? maxFileBytes = null,
        CancellationToken cancellationToken = default)
    {
        List<string> arguments =
        [
            "diff",
            .. DiffArgs.Patch,
            .. DiffArgs.Whitespace(whitespace),
            "-M",
        ];

        if (staged)
        {
            arguments.Add("--cached");
        }

        AddPathFilters(arguments, paths);
        return ReadFilesAsync(repoPath, arguments, whitespace, maxFileBytes, cancellationToken);
    }

    /// <summary>
    /// The diffs of many paths from one git call. A file over the limit stops git, so each such file costs one more call.
    /// </summary>
    public Task<IReadOnlyList<DiffFile>> ReadWorkingDiffOfManyAsync(
        string repoPath,
        IReadOnlyList<string> paths,
        bool staged,
        bool renames,
        DiffWhitespace whitespace,
        int? maxFileBytes,
        CancellationToken cancellationToken = default)
    {
        List<string> arguments =
        [
            "diff",
            .. DiffArgs.Patch,
            .. DiffArgs.Whitespace(whitespace),
            renames ? "-M" : "--no-renames",
        ];

        if (staged)
        {
            arguments.Add("--cached");
        }

        AddPathFilters(arguments, paths);
        return ReadEveryFileAsync(repoPath, arguments, whitespace, maxFileBytes, cancellationToken);
    }

    // Git is stopped at a file over the limit. The paths after it still need their diff.
    private async Task<IReadOnlyList<DiffFile>> ReadEveryFileAsync(
        string repoPath,
        IReadOnlyList<string> arguments,
        DiffWhitespace whitespace,
        int? maxFileBytes,
        CancellationToken cancellationToken,
        int? normalExitCode = null)
    {
        var files = new List<DiffFile>();
        var rest = arguments.ToList();
        var firstPath = rest.IndexOf("--") + 1;
        while (true)
        {
            var read = await ReadFilesAsync(repoPath, rest, whitespace, maxFileBytes, cancellationToken, normalExitCode)
                .ConfigureAwait(false);
            files.AddRange(read);
            if (firstPath == 0 || read is not [.., { IsTooLarge: true }])
            {
                return files;
            }

            var seen = read.SelectMany(file => new[] { file.OldPath, file.NewPath }).ToHashSet(StringComparer.Ordinal);
            var left = rest.Skip(firstPath).Where(path => !seen.Contains(path)).ToList();
            // With no path left, git would compare every file.
            if (left.Count == 0 || left.Count == rest.Count - firstPath)
            {
                return files;
            }

            rest = [.. rest.Take(firstPath), .. left];
        }
    }

    /// <summary>Compares two files on disk. It runs no diff program of the repository.</summary>
    public async Task<IReadOnlyList<DiffFile>> ReadFileDiffAsync(
        string repoPath,
        string oldPath,
        string newPath,
        int? maxFileBytes = null,
        CancellationToken cancellationToken = default)
    {
        string[] arguments = ["diff", "--no-index", "--no-ext-diff", "--no-textconv", .. DiffArgs.Patch, "--", oldPath, newPath];
        // 1 means that the files differ.
        return await ReadFilesAsync(repoPath, arguments, DiffWhitespace.Exact, maxFileBytes, cancellationToken, normalExitCode: 1)
            .ConfigureAwait(false);
    }

    /// <param name="maxFileBytes">
    /// Null reads all. Else git is stopped at the first file with a larger patch. That file is the last one of the
    /// result: it has <see cref="DiffFile.IsTooLarge"/> and no hunks.
    /// </param>
    internal async Task<IReadOnlyList<DiffFile>> ReadFilesAsync(
        string repoPath,
        IReadOnlyList<string> arguments,
        DiffWhitespace whitespace,
        int? maxFileBytes,
        CancellationToken cancellationToken,
        int? normalExitCode = null)
    {
        if (maxFileBytes is null)
        {
            var result = await _runner.RunAsync(
                repoPath,
                arguments,
                new GitOptions { BackgroundRead = true, ThrowOnError = normalExitCode is null },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0 && result.ExitCode != normalExitCode)
            {
                throw new InvalidOperationException($"Git could not compare the files.\n{result.StandardError}");
            }

            return await AddOldTextAsync(Parse(result.StandardOutput, whitespace)).ConfigureAwait(false);
        }

        // Only the size of one file is limited: these reads had no other limit before.
        using var budget = new PatchReadBudget(long.MaxValue, int.MaxValue, TimeSpan.FromDays(1), maxFileBytes);
        var patch = await _runner.ReadPatchAsync(repoPath, arguments, budget, normalExitCode, cancellationToken)
            .ConfigureAwait(false);
        var files = MarkLargeFile(Parse(TextEncodings.Utf8NoBom.GetString(patch.Output), whitespace), patch.EndsInLargeFile);
        return await AddOldTextAsync(files).ConfigureAwait(false);

        async Task<IReadOnlyList<DiffFile>> AddOldTextAsync(IReadOnlyList<DiffFile> visible) =>
            NeedsOldText(visible, whitespace)
                ? WithOldText(visible, await ReadEveryFileAsync(
                    repoPath, WithoutIgnoreAll(arguments), DiffWhitespace.Exact, maxFileBytes, cancellationToken, normalExitCode).ConfigureAwait(false))
                : visible;
    }

    private static bool NeedsOldText(IReadOnlyList<DiffFile> files, DiffWhitespace whitespace) =>
        whitespace == DiffWhitespace.IgnoreAll
        && files.Any(file => file.Hunks.Any(hunk => hunk.Lines.Any(line => line.Kind == DiffLineKind.Context)));

    private static IReadOnlyList<string> WithoutIgnoreAll(IReadOnlyList<string> arguments)
    {
        var exact = arguments.ToList();
        // The first one is the option: a path of the same name comes after it.
        exact.Remove("-w");
        return exact;
    }

    // With "-w" git takes the context lines from the new file. The exact diff has the old text of each one that differs.
    private static IReadOnlyList<DiffFile> WithOldText(IReadOnlyList<DiffFile> visible, IReadOnlyList<DiffFile> exact)
    {
        var oldTexts = new Dictionary<(string Path, int Number), string>();
        foreach (var file in exact)
        {
            foreach (var line in file.Hunks.SelectMany(hunk => hunk.Lines))
            {
                if (line.OldNo is { } number)
                {
                    oldTexts.TryAdd((file.OldPath, number), line.Text);
                }
            }
        }

        DiffLine Restore(string path, DiffLine line) =>
            line.Kind == DiffLineKind.Context
            && line.OldNo is { } number
            && oldTexts.TryGetValue((path, number), out var old)
            && old != line.Text
                ? line with { OldText = old }
                : line;

        return
        [
            .. visible.Select(file => file with
            {
                Hunks = [.. file.Hunks.Select(hunk => hunk with { Lines = [.. hunk.Lines.Select(line => Restore(file.OldPath, line))] })],
            }),
        ];
    }

    private static IReadOnlyList<DiffFile> MarkLargeFile(IReadOnlyList<DiffFile> files, bool endsInLargeFile) =>
        endsInLargeFile && files.Count > 0
            ? [.. files.Take(files.Count - 1), files[^1] with { Hunks = [], IsTooLarge = true }]
            : files;

    public async Task<IReadOnlyList<FileChange>> ReadCommitFileChangesAsync(
        string repoPath,
        string sha,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["show", "--no-show-signature", "--encoding=UTF-8", "--format=", "--raw", "--no-abbrev", "-z", "-M", "--diff-merges=first-parent", sha],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ParseRaw(result.StandardOutput);
    }

    public async Task<IReadOnlyList<FileChange>> ReadComparisonFileChangesAsync(
        string repoPath,
        string fromSha,
        string toSha,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["diff", "--raw", "--no-abbrev", "-z", "-M", fromSha, toSha],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ParseRaw(result.StandardOutput);
    }

    public Task<IReadOnlyList<DiffFile>> ReadComparisonDiffAsync(
        string repoPath,
        string fromSha,
        string toSha,
        string? path = null,
        string? oldPath = null,
        DiffWhitespace whitespace = DiffWhitespace.Exact,
        int? maxFileBytes = null,
        CancellationToken cancellationToken = default) =>
        ReadComparisonDiffAsync(repoPath, fromSha, toSha, BuildPathFilter(path, oldPath), whitespace, maxFileBytes, cancellationToken);

    public Task<IReadOnlyList<DiffFile>> ReadComparisonDiffAsync(
        string repoPath,
        string fromSha,
        string toSha,
        IReadOnlyList<string> paths,
        DiffWhitespace whitespace = DiffWhitespace.Exact,
        int? maxFileBytes = null,
        CancellationToken cancellationToken = default)
    {
        List<string> arguments =
        [
            "diff",
            .. DiffArgs.Patch,
            .. DiffArgs.Whitespace(whitespace),
            "-M",
            fromSha,
            toSha,
        ];

        AddPathFilters(arguments, paths);
        return ReadFilesAsync(repoPath, arguments, whitespace, maxFileBytes, cancellationToken);
    }

    public Task<BoundedDiffResult> ReadComparisonDiffBoundedAsync(
        string repoPath,
        string fromSha,
        string toSha,
        PatchReadBudget budget,
        string? path = null,
        string? oldPath = null,
        DiffWhitespace whitespace = DiffWhitespace.Exact,
        bool detectRenames = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(budget);
        List<string> arguments =
        [
            "diff",
            .. DiffArgs.Patch,
            .. DiffArgs.Whitespace(whitespace),
            detectRenames ? "-M" : "--no-renames",
            fromSha,
            toSha,
        ];

        AddPathFilters(arguments, BuildPathFilter(path, oldPath));
        return ReadBoundedAsync(repoPath, arguments, budget, whitespace, cancellationToken);
    }

    public async Task<BoundedDiffResult> ReadRenameDiffBoundedAsync(
        string repoPath,
        string fromSha,
        string toSha,
        FileChange change,
        DiffWhitespace whitespace,
        PatchReadBudget budget,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(budget);
        cancellationToken.ThrowIfCancellationRequested();
        var oldPath = change.OldPath ?? change.Path;
        var newPath = change.Path;
        var oldMode = change.OldMode;
        var newMode = change.NewMode;
        var oldOid = change.OldOid;
        var newOid = change.NewOid;
        var modeChanged = !string.IsNullOrEmpty(oldMode)
            && !string.IsNullOrEmpty(newMode)
            && !string.Equals(oldMode, newMode, StringComparison.Ordinal);
        var typeChanged = modeChanged && !string.Equals(ModeFamily(oldMode), ModeFamily(newMode), StringComparison.Ordinal);
        if (string.Equals(oldOid, newOid, StringComparison.Ordinal)
            || string.Equals(oldMode, "160000", StringComparison.Ordinal)
            || string.Equals(newMode, "160000", StringComparison.Ordinal))
        {
            return new BoundedDiffResult(
                BoundedDiffStatus.Complete,
                [
                    new DiffFile(
                        oldPath,
                        newPath,
                        IsBinary: false,
                        IsNewFile: false,
                        IsDeletedFile: false,
                        IsRenamed: true,
                        [],
                        OldBlobId: oldMode == "160000" || newMode == "160000" ? null : oldOid,
                        NewBlobId: oldMode == "160000" || newMode == "160000" ? null : newOid,
                        IgnoresWhitespace: whitespace != DiffWhitespace.Exact,
                        ChangesMode: modeChanged,
                        OldMode: oldMode,
                        NewMode: newMode,
                        IsTypeChange: typeChanged),
                ]);
        }

        List<string> arguments =
        [
            "diff",
            .. DiffArgs.Patch,
            .. DiffArgs.Whitespace(whitespace),
            $"{fromSha}:{oldPath}",
            $"{toSha}:{newPath}",
            "--",
        ];
        var result = await ReadBoundedAsync(repoPath, arguments, budget, whitespace, cancellationToken).ConfigureAwait(false);
        if (result.Status != BoundedDiffStatus.Complete || result.Files.Count == 0)
        {
            return result;
        }

        var mapped = new List<DiffFile>(result.Files.Count);
        foreach (var file in result.Files)
        {
            mapped.Add(file with
            {
                OldPath = oldPath,
                NewPath = newPath,
                IsNewFile = false,
                IsDeletedFile = false,
                IsRenamed = true,
                OldBlobId = oldOid,
                NewBlobId = newOid,
                IgnoresWhitespace = whitespace != DiffWhitespace.Exact,
                ChangesMode = modeChanged,
                OldMode = oldMode,
                NewMode = newMode,
                IsTypeChange = typeChanged,
            });
        }

        return new BoundedDiffResult(result.Status, mapped);
    }

    private static string? ModeFamily(string? mode) =>
        string.IsNullOrEmpty(mode) ? null : mode.Length >= 3 ? mode[..3] : mode;

    private async Task<BoundedDiffResult> ReadBoundedAsync(
        string repoPath,
        IReadOnlyList<string> arguments,
        PatchReadBudget budget,
        DiffWhitespace whitespace,
        CancellationToken cancellationToken)
    {
        PatchRead patch;
        try
        {
            patch = await _runner.ReadPatchAsync(repoPath, arguments, budget, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (budget.IsTimedOut)
            {
                return new BoundedDiffResult(BoundedDiffStatus.TimedOut, []);
            }

            throw;
        }
        catch (PatchReadLimitException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return budget.IsTimedOut
                ? new BoundedDiffResult(BoundedDiffStatus.TimedOut, [])
                : new BoundedDiffResult(BoundedDiffStatus.LimitExceeded, []);
        }
        catch (PatchReadTimedOutException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new BoundedDiffResult(BoundedDiffStatus.TimedOut, []);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (budget.IsTimedOut)
        {
            return new BoundedDiffResult(BoundedDiffStatus.TimedOut, []);
        }

        try
        {
            var text = TextEncodings.Utf8NoBom.GetString(patch.Output);
            var files = MarkLargeFile(ParseBounded(text, whitespace, budget, cancellationToken), patch.EndsInLargeFile);
            cancellationToken.ThrowIfCancellationRequested();
            if (NeedsOldText(files, whitespace))
            {
                // Its own budget: the read of the old text must not use up the limit of the caller.
                using var exactBudget = new PatchReadBudget(budget.MaxOutputBytes, budget.MaxLineBytes, maxFileBytes: budget.MaxFileBytes);
                var exact = await ReadBoundedAsync(
                    repoPath, WithoutIgnoreAll(arguments), exactBudget, DiffWhitespace.Exact, cancellationToken).ConfigureAwait(false);
                // Over a limit there is no old text: the diff itself still shows.
                files = WithOldText(files, exact.Files);
            }

            return budget.IsTimedOut
                ? new BoundedDiffResult(BoundedDiffStatus.TimedOut, [])
                : new BoundedDiffResult(BoundedDiffStatus.Complete, files);
        }
        catch (PatchReadTimedOutException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new BoundedDiffResult(BoundedDiffStatus.TimedOut, []);
        }
    }

    private static IReadOnlyList<DiffFile> ParseBounded(
        string patch,
        DiffWhitespace whitespace,
        PatchReadBudget budget,
        CancellationToken cancellationToken)
    {
        var timeoutToken = budget.TimeoutToken;
        ThrowIfParseStopped(cancellationToken, timeoutToken);
        var files = Parse(patch, cancellationToken, timeoutToken);
        if (whitespace == DiffWhitespace.Exact)
        {
            return files;
        }

        var marked = new List<DiffFile>(files.Count);
        foreach (var file in files)
        {
            ThrowIfParseStopped(cancellationToken, timeoutToken);
            marked.Add(file with { IgnoresWhitespace = true });
        }

        ThrowIfParseStopped(cancellationToken, timeoutToken);
        return marked;
    }

    private static List<string> BuildPathFilter(string? path, string? oldPath)
    {
        var paths = new List<string>(2);
        if (!string.IsNullOrEmpty(oldPath)
            && !string.Equals(oldPath, path, StringComparison.Ordinal))
        {
            paths.Add(oldPath);
        }

        if (!string.IsNullOrEmpty(path))
        {
            paths.Add(path);
        }

        return paths;
    }

    private static void AddPathFilters(List<string> arguments, IReadOnlyList<string> paths)
    {
        var filtered = new List<string>(paths.Count);
        foreach (var path in paths)
        {
            if (!string.IsNullOrEmpty(path)
                && !filtered.Contains(path, StringComparer.Ordinal))
            {
                filtered.Add(path);
            }
        }

        if (filtered.Count == 0)
        {
            return;
        }

        arguments.Add("--");
        arguments.AddRange(filtered);
    }

    /// <summary>Parses the output of <c>git show --raw -z -M</c> or <c>git diff --raw -z -M</c>.</summary>
    public static IReadOnlyList<FileChange> ParseRaw(string output)
    {
        var changes = new List<FileChange>();
        var tokens = output.Split('\0');
        var i = 0;

        while (i < tokens.Length)
        {
            var meta = tokens[i++];
            if (meta.Length == 0)
            {
                continue;
            }

            if (!meta.StartsWith(':'))
            {
                break;
            }

            var fields = meta[1..].Split(' ');
            if (fields.Length < 5)
            {
                break;
            }

            var oldMode = NonZero(fields[0]);
            var newMode = NonZero(fields[1]);
            var oldOid = NonZero(fields[2]);
            var newOid = NonZero(fields[3]);
            var status = fields[4];
            var code = status.Length > 0 ? status[0] : 'M';
            if (code is 'R' or 'C')
            {
                if (i + 1 >= tokens.Length)
                {
                    break;
                }

                var oldPath = tokens[i++];
                var newPath = tokens[i++];
                changes.Add(new FileChange(
                    newPath,
                    oldPath,
                    code == 'R' ? FileChangeStatus.Renamed : FileChangeStatus.Copied,
                    IsStaged: false)
                {
                    OldOid = oldOid,
                    NewOid = newOid,
                    OldMode = oldMode,
                    NewMode = newMode,
                });
            }
            else
            {
                if (i >= tokens.Length)
                {
                    break;
                }

                var path = tokens[i++];
                var kind = code switch
                {
                    'A' => FileChangeStatus.Added,
                    'D' => FileChangeStatus.Deleted,
                    'T' => FileChangeStatus.TypeChanged,
                    'U' => FileChangeStatus.Unmerged,
                    _ => FileChangeStatus.Modified,
                };
                changes.Add(new FileChange(path, null, kind, IsStaged: false)
                {
                    OldOid = oldOid,
                    NewOid = newOid,
                    OldMode = oldMode,
                    NewMode = newMode,
                });
            }
        }

        return changes;
    }

    private static string? NonZero(string value) =>
        value.Length == 0 || value.All(character => character == '0') ? null : value;

    public static IReadOnlyList<FileChange> ParseNameStatus(string output)
    {
        var changes = new List<FileChange>();
        var tokens = output.Split('\0');
        var i = 0;

        while (i < tokens.Length)
        {
            var statusToken = tokens[i++];
            if (statusToken.Length == 0)
            {
                continue;
            }

            var code = statusToken[0];
            if (code is 'R' or 'C')
            {
                if (i + 1 >= tokens.Length)
                {
                    break;
                }

                var oldPath = tokens[i++];
                var newPath = tokens[i++];
                changes.Add(new FileChange(
                    newPath,
                    oldPath,
                    code == 'R' ? FileChangeStatus.Renamed : FileChangeStatus.Copied,
                    IsStaged: false));
            }
            else
            {
                if (i >= tokens.Length)
                {
                    break;
                }

                var path = tokens[i++];
                var status = code switch
                {
                    'M' => FileChangeStatus.Modified,
                    'A' => FileChangeStatus.Added,
                    'D' => FileChangeStatus.Deleted,
                    'T' => FileChangeStatus.TypeChanged,
                    'U' => FileChangeStatus.Unmerged,
                    _ => FileChangeStatus.Modified,
                };
                changes.Add(new FileChange(path, null, status, IsStaged: false));
            }
        }

        return changes;
    }

    private static IReadOnlyList<DiffFile> Parse(string patch, DiffWhitespace whitespace) =>
        whitespace == DiffWhitespace.Exact
            ? Parse(patch)
            : [.. Parse(patch).Select(file => file with { IgnoresWhitespace = true })];

    public static IReadOnlyList<DiffFile> Parse(string patch) =>
        Parse(patch, CancellationToken.None, CancellationToken.None);

    private static IReadOnlyList<DiffFile> Parse(
        string patch,
        CancellationToken cancellationToken,
        CancellationToken timeoutToken)
    {
        var files = new List<DiffFile>();
        FileBuilder? current = null;
        var start = 0;

        while (start < patch.Length)
        {
            ThrowIfParseStopped(cancellationToken, timeoutToken);
            var newline = patch.IndexOf('\n', start);
            string line;
            if (newline < 0)
            {
                line = patch[start..];
                start = patch.Length;
            }
            else
            {
                line = patch[start..newline];
                start = newline + 1;
            }

            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                current?.FinishHunk();
                if (current is not null)
                {
                    files.Add(current.Build());
                }

                current = new FileBuilder(line);
                continue;
            }

            if (current is null)
            {
                continue;
            }

            if (line.StartsWith("@@", StringComparison.Ordinal))
            {
                current.FinishHunk();
                current.StartHunk(line);
                continue;
            }

            if (current.InHunk)
            {
                if (line.Length == 0)
                {
                    current.AddContext(string.Empty);
                    continue;
                }

                if (line[0] == '\\')
                {
                    current.MarkLastLineNoNewline();
                    continue;
                }

                if (line[0] == ' ')
                {
                    current.AddContext(line[1..]);
                }
                else if (line[0] == '+')
                {
                    current.AddAdded(line[1..]);
                }
                else if (line[0] == '-')
                {
                    current.AddRemoved(line[1..]);
                }

                continue;
            }

            current.ProcessHeader(line);
        }

        ThrowIfParseStopped(cancellationToken, timeoutToken);
        if (current is not null)
        {
            current.FinishHunk();
            files.Add(current.Build());
        }

        ThrowIfParseStopped(cancellationToken, timeoutToken);
        return files;
    }

    private static void ThrowIfParseStopped(CancellationToken cancellationToken, CancellationToken timeoutToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (timeoutToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new PatchReadTimedOutException();
        }
    }

    private static string StripPrefix(string path, char prefix)
    {
        if (path.Length >= 2 && path[0] == prefix && path[1] == '/')
        {
            return path[2..];
        }

        return path;
    }

    // Returns the index of the space between the old and the new path in "diff --git" arguments.
    private static int FindPathSeparator(string rest)
    {
        if (rest.StartsWith('"'))
        {
            var closing = FindClosingQuote(rest);
            return closing >= 0 && closing + 1 < rest.Length && rest[closing + 1] == ' ' ? closing + 1 : -1;
        }

        // A file with no "---" line has its name only here, and a folder name can end with " b". Without a rename both
        // names are equal, so the line splits in the middle.
        var middle = rest.Length / 2;
        if (rest.Length % 2 == 1
            && rest.StartsWith("a/", StringComparison.Ordinal)
            && rest.AsSpan(middle).StartsWith(" b/")
            && rest.AsSpan(2, middle - 2).SequenceEqual(rest.AsSpan(middle + 3)))
        {
            return middle;
        }

        var quotedSecond = rest.IndexOf(" \"b/", StringComparison.Ordinal);
        return quotedSecond >= 0 ? quotedSecond : rest.IndexOf(" b/", StringComparison.Ordinal);
    }

    private static int FindClosingQuote(string text)
    {
        for (var i = 1; i < text.Length; i++)
        {
            if (text[i] == '\\')
            {
                i++;
            }
            else if (text[i] == '"')
            {
                return i;
            }
        }

        return -1;
    }

    // Git writes a path with a double quote, a backslash or a control character as a C-style quoted string.
    private static string UnquotePath(string path)
    {
        if (path.Length < 2 || path[0] != '"' || path[^1] != '"')
        {
            return path;
        }

        var raw = Encoding.UTF8.GetBytes(path[1..^1]);
        var bytes = new List<byte>(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            if (raw[i] != '\\' || i + 1 >= raw.Length)
            {
                bytes.Add(raw[i]);
                continue;
            }

            var escaped = raw[++i];
            if (escaped is >= (byte)'0' and <= (byte)'7')
            {
                var value = escaped - '0';
                for (var digits = 1; digits < 3 && i + 1 < raw.Length && raw[i + 1] is >= (byte)'0' and <= (byte)'7'; digits++)
                {
                    value = (value * 8) + (raw[++i] - '0');
                }

                bytes.Add((byte)value);
                continue;
            }

            bytes.Add(escaped switch
            {
                (byte)'a' => 7,
                (byte)'b' => 8,
                (byte)'t' => 9,
                (byte)'n' => 10,
                (byte)'v' => 11,
                (byte)'f' => 12,
                (byte)'r' => 13,
                _ => escaped,
            });
        }

        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private sealed class FileBuilder
    {
        private readonly List<DiffHunk> _hunks = new();
        private readonly List<DiffLine> _hunkLines = new();
        private string? _hunkHeader;
        private int _oldLine;
        private int _newLine;
        private bool _isBinary;
        private bool _isNewFile;
        private bool _isDeletedFile;
        private bool _isRenamed;
        private bool _hasDecodingErrors;
        private bool _isNotFile;
        private bool _changesMode;
        private string? _oldBlobId;
        private string? _newBlobId;
        private string? _oldMode;
        private string? _newMode;

        public FileBuilder(string diffLine)
        {
            var rest = diffLine["diff --git ".Length..];
            var marker = FindPathSeparator(rest);
            if (marker >= 0)
            {
                OldPath = StripPrefix(UnquotePath(rest[..marker]), 'a');
                NewPath = StripPrefix(UnquotePath(rest[(marker + 1)..]), 'b');
            }
            else
            {
                OldPath = rest;
                NewPath = rest;
            }
        }

        public string OldPath { get; private set; }

        public string NewPath { get; private set; }

        public bool InHunk => _hunkHeader is not null;

        public void ProcessHeader(string line)
        {
            if (line.StartsWith("new file mode ", StringComparison.Ordinal))
            {
                _isNewFile = true;
                _newMode = ReadMode(line);
            }
            else if (line.StartsWith("deleted file mode ", StringComparison.Ordinal))
            {
                _isDeletedFile = true;
                _oldMode = ReadMode(line);
            }
            else if (line.StartsWith("old mode ", StringComparison.Ordinal))
            {
                _oldMode = ReadMode(line);
            }
            else if (line.StartsWith("new mode ", StringComparison.Ordinal))
            {
                _changesMode = true;
                _newMode = ReadMode(line);
            }
            else if (line.StartsWith("index ", StringComparison.Ordinal))
            {
                ReadIndex(line["index ".Length..]);
            }
            else if (line.StartsWith("rename from ", StringComparison.Ordinal))
            {
                OldPath = UnquotePath(line["rename from ".Length..]);
                _isRenamed = true;
            }
            else if (line.StartsWith("rename to ", StringComparison.Ordinal))
            {
                NewPath = UnquotePath(line["rename to ".Length..]);
                _isRenamed = true;
            }
            else if (line.StartsWith("--- ", StringComparison.Ordinal))
            {
                var path = UnquotePath(line[4..].TrimEnd('\t'));
                if (path == "/dev/null")
                {
                    _isNewFile = true;
                    OldPath = string.Empty;
                }
                else
                {
                    OldPath = StripPrefix(path, 'a');
                }
            }
            else if (line.StartsWith("+++ ", StringComparison.Ordinal))
            {
                var path = UnquotePath(line[4..].TrimEnd('\t'));
                if (path == "/dev/null")
                {
                    _isDeletedFile = true;
                    NewPath = string.Empty;
                }
                else
                {
                    NewPath = StripPrefix(path, 'b');
                }
            }
            else if (line.StartsWith("Binary files ", StringComparison.Ordinal)
                || line.StartsWith("GIT binary patch", StringComparison.Ordinal))
            {
                _isBinary = true;
            }
        }

        // "index <old>..<new> <mode>". The mode is missing when it changed.
        private void ReadIndex(string value)
        {
            var space = value.IndexOf(' ');
            if (space >= 0)
            {
                _oldMode = _newMode = ReadMode(value);
                value = value[..space];
            }

            var dots = value.IndexOf("..", StringComparison.Ordinal);
            if (dots >= 0)
            {
                _oldBlobId = BlobId(value[..dots]);
                _newBlobId = BlobId(value[(dots + 2)..]);
            }
        }

        // A symbolic link and a submodule have no text of their own.
        private string ReadMode(string line)
        {
            var mode = line[(line.LastIndexOf(' ') + 1)..];
            _isNotFile |= mode is "120000" or "160000";
            return mode;
        }

        // All zeros means that this side has no file.
        private static string? BlobId(string id) => id.AsSpan().ContainsAnyExcept('0') ? id : null;

        public void StartHunk(string header)
        {
            _hunkHeader = header;
            _hunkLines.Clear();
            _oldLine = 0;
            _newLine = 0;
            ParseHunkStarts(header, out _oldLine, out _newLine);
            _hunkLines.Add(new DiffLine(DiffLineKind.HunkHeader, null, null, header));
        }

        public void AddContext(string text)
        {
            AddLine(new DiffLine(DiffLineKind.Context, _oldLine++, _newLine++, text));
        }

        public void AddAdded(string text)
        {
            AddLine(new DiffLine(DiffLineKind.Added, null, _newLine++, text));
        }

        public void AddRemoved(string text)
        {
            AddLine(new DiffLine(DiffLineKind.Removed, _oldLine++, null, text));
        }

        private void AddLine(DiffLine line)
        {
            // Stdout is read as UTF-8, so bytes in another encoding arrive as the replacement character.
            _hasDecodingErrors |= line.Text.Contains('\uFFFD');
            _hunkLines.Add(line);
        }

        public void MarkLastLineNoNewline()
        {
            if (_hunkLines.Count > 0)
            {
                _hunkLines[^1] = _hunkLines[^1] with { NoNewline = true };
            }
        }

        public void FinishHunk()
        {
            if (_hunkHeader is null)
            {
                return;
            }

            _hunks.Add(new DiffHunk(_hunkHeader, _hunkLines.ToArray()));
            _hunkHeader = null;
            _hunkLines.Clear();
        }

        public DiffFile Build() => new(
            OldPath,
            NewPath,
            _isBinary,
            _isNewFile,
            _isDeletedFile,
            _isRenamed,
            _hunks.ToArray(),
            _hasDecodingErrors,
            _isNotFile ? null : _oldBlobId,
            _isNotFile ? null : _newBlobId,
            ChangesMode: _changesMode,
            OldMode: _oldMode,
            NewMode: _newMode);

        private static void ParseHunkStarts(string header, out int oldLine, out int newLine)
        {
            oldLine = 0;
            newLine = 0;
            var tokens = header.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length >= 3)
            {
                oldLine = ParseRangeStart(tokens[1]);
                newLine = ParseRangeStart(tokens[2]);
            }
        }

        private static int ParseRangeStart(string token)
        {
            var value = token[0] is '-' or '+' ? token[1..] : token;
            var comma = value.IndexOf(',');
            if (comma >= 0)
            {
                value = value[..comma];
            }

            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : 0;
        }
    }
}
