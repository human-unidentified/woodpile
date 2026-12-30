using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Parsing;

public sealed class WorktreeParser
{
    private readonly GitRunner _runner;

    public WorktreeParser(GitRunner runner)
    {
        _runner = runner;
    }

    public async Task<IReadOnlyList<WorktreeInfo>> ReadAsync(
        string repoPath,
        CancellationToken cancellationToken = default)
    {
        // "-z" needs Git 2.36. Without it, a line break in a path looks like the end of the field.
        var nulFields = _runner.Version is not { } version || version >= new GitVersion(2, 36, 0);
        var result = await _runner.RunAsync(
            repoPath,
            nulFields ? ["worktree", "list", "--porcelain", "-z"] : ["worktree", "list", "--porcelain"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var worktrees = Parse(result.StandardOutput, nulFields ? '\0' : '\n');
        return worktrees
            .Select(worktree => worktree with { Path = NormalizePath(worktree.Path) })
            .ToList();
    }

    private static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    public static IReadOnlyList<WorktreeInfo> Parse(string output, char fieldEnd = '\n')
    {
        var worktrees = new List<WorktreeInfo>();
        string? path = null;
        var head = string.Empty;
        string? branch = null;
        var detached = false;
        var locked = false;
        var prunable = false;

        void Flush()
        {
            if (path is null)
            {
                return;
            }

            worktrees.Add(new WorktreeInfo(
                path,
                head,
                detached ? null : branch,
                IsMain: worktrees.Count == 0,
                locked,
                prunable));

            path = null;
            head = string.Empty;
            branch = null;
            detached = false;
            locked = false;
            prunable = false;
        }

        foreach (var field in output.Split(fieldEnd))
        {
            var line = fieldEnd == '\n' ? field.TrimEnd('\r') : field;
            if (line.Length == 0)
            {
                Flush();
                continue;
            }

            if (line.StartsWith("worktree ", StringComparison.Ordinal))
            {
                Flush();
                path = line["worktree ".Length..];
            }
            else if (line.StartsWith("HEAD ", StringComparison.Ordinal))
            {
                head = line["HEAD ".Length..];
            }
            else if (line.StartsWith("branch ", StringComparison.Ordinal))
            {
                var reference = line["branch ".Length..];
                branch = reference.StartsWith("refs/heads/", StringComparison.Ordinal)
                    ? reference["refs/heads/".Length..]
                    : reference;
            }
            else if (line == "detached")
            {
                detached = true;
            }
            else if (line == "locked" || line.StartsWith("locked ", StringComparison.Ordinal))
            {
                locked = true;
            }
            else if (line == "prunable" || line.StartsWith("prunable ", StringComparison.Ordinal))
            {
                prunable = true;
            }
        }

        Flush();
        return worktrees;
    }
}
