using System.ComponentModel;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

/// <summary>Refreshes the parts of a tab one by one. A part that fails does not stop the next one.</summary>
public static class RefreshParts
{
    public const RepoChangeKind All = RepoChangeKind.Status | RepoChangeKind.Worktrees | RepoChangeKind.Refs | RepoChangeKind.Submodules;

    // The other parts use the status, so it is first.
    private static readonly RepoChangeKind[] Order =
        [RepoChangeKind.Status, RepoChangeKind.Worktrees, RepoChangeKind.Refs, RepoChangeKind.Submodules];

    /// <returns>The failed parts and the first error.</returns>
    public static async Task<(RepoChangeKind Failed, Exception? Error)> RunAsync(RepoChangeKind parts, Func<RepoChangeKind, Task> refresh)
    {
        var failed = RepoChangeKind.None;
        Exception? error = null;
        foreach (var part in Order.Where(part => (parts & part) != 0))
        {
            try
            {
                await refresh(part);
            }
            catch (Exception exception) when (IsReadError(exception))
            {
                failed |= part;
                error ??= exception;
            }
        }

        return (failed, error);
    }

    /// <summary>The parts that a stage, unstage or discard changes, besides the status.</summary>
    public static RepoChangeKind AfterIndexCommand(RepoStatus? before, RepoStatus? after) =>
        HasSubmodule(before) || HasSubmodule(after) ? RepoChangeKind.Submodules : RepoChangeKind.None;

    private static bool HasSubmodule(RepoStatus? status) => status?.Changes.Any(change => change.IsSubmodule) == true;

    public static bool IsReadError(Exception exception) =>
        exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception;
}
