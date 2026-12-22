using System.Runtime.CompilerServices;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

public sealed class RepoTreeOps
{
    private static readonly GitOptions ReadOptions = new() { BackgroundRead = true };

    private readonly GitRunner _runner;

    public RepoTreeOps(GitRunner runner)
    {
        _runner = runner;
    }

    /// <summary>Returns the commit SHA of a branch, tag, SHA or other ref. An unknown ref raises <see cref="GitException"/>.</summary>
    public async Task<string> ResolveCommitAsync(
        string repoPath,
        string reference,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner
            .RunAsync(
                repoPath,
                ["rev-parse", "--verify", "--end-of-options", $"{reference}^{{commit}}"],
                ReadOptions,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return result.StandardOutput.Trim();
    }

    /// <summary>Lists the direct children of a tree. Git order: folders and files are mixed.</summary>
    public async Task<IReadOnlyList<TreeEntry>> ListAsync(
        string repoPath,
        string treeOid,
        CancellationToken cancellationToken = default)
    {
        var result = await _runner
            .RunAsync(repoPath, ["ls-tree", "-z", "-l", treeOid], ReadOptions, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return LsTreeParser.Parse(result.StandardOutput);
    }

    /// <summary>Streams the paths of all files and submodules in a commit.</summary>
    public async IAsyncEnumerable<string> ListAllPathsAsync(
        string repoPath,
        string commitSha,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var path in _runner
            .StreamAsync(repoPath, ["ls-tree", "-r", "-z", "--name-only", commitSha], '\0', ReadOptions, cancellationToken)
            .ConfigureAwait(false))
        {
            yield return path;
        }
    }
}
