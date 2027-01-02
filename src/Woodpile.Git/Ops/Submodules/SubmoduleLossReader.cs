using System.Diagnostics.CodeAnalysis;
using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>Finds the commits that "git submodule update" leaves with no ref.</summary>
[SuppressMessage("Design", "CA1001", Justification = "The semaphore never creates a wait handle, so there is nothing to free.")]
public sealed class SubmoduleLossReader
{
    // Without them git looks for the folder of the submodule, which can be gone.
    internal static readonly string[] InGitFolder = ["--git-dir=.", "--work-tree=."];

    private readonly GitRunner _runner;
    private readonly SemaphoreSlim _processes = new(4);

    public SubmoduleLossReader(GitRunner runner)
    {
        _runner = runner;
    }

    /// <summary>
    /// The submodules, also nested ones, that an update moves away from a commit that no ref has and that the parent
    /// did not publish.
    /// </summary>
    public Task<IReadOnlyList<SubmoduleHead>> ReadLostHeadsAsync(string repoPath, CancellationToken cancellationToken = default) =>
        ReadLostHeadsAsync(new Place(repoPath, IsGitFolder: false), parentMoves: false, cancellationToken);

    /// <summary>
    /// True when a remote branch of the parent has this commit for the submodule. Then the commit came from a remote,
    /// although a shallow clone or a deleted branch leaves it with no ref.
    /// </summary>
    /// <param name="gitOptions">Options of git itself, for example <see cref="InGitFolder"/>.</param>
    internal static async Task<bool> IsPublishedByParentAsync(
        GitRunner runner,
        string parent,
        IReadOnlyList<string> gitOptions,
        string path,
        string sha,
        CancellationToken cancellationToken)
    {
        var commit = await runner.RunAsync(
            parent,
            // The first commit of a shallow parent can be the only one that has the submodule.
            [.. gitOptions, "-c", "log.showRoot=true", "log", "--remotes", "-1", "--no-show-signature", "--ignore-submodules=none", "--format=%H", $"--find-object={sha}", "--", path],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return commit.StandardOutput.Trim().Length > 0;
    }

    // "git submodule status" does not show the HEAD of a submodule that is not in the git config or whose folder is gone.
    private async Task<IReadOnlyList<SubmoduleHead>> ReadLostHeadsAsync(Place parent, bool parentMoves, CancellationToken cancellationToken)
    {
        var names = await ReadNamesAsync(parent, cancellationToken).ConfigureAwait(false);
        if (names.Count == 0)
        {
            return [];
        }

        var index = await RunAsync(parent, ["ls-files", "--stage", "-z"], new GitOptions { BackgroundRead = true }, cancellationToken).ConfigureAwait(false);
        var lost = await Task.WhenAll(index.StandardOutput
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            // "160000 sha 0<tab>path". git does not update a submodule in a conflict, which has another stage.
            .Where(line => line.StartsWith("160000 ", StringComparison.Ordinal) && line.Contains(" 0\t", StringComparison.Ordinal))
            .Select(line => (Path: line[(line.IndexOf('\t') + 1)..], Recorded: line.Split(' ')[1]))
            .Where(link => names.ContainsKey(link.Path))
            .Select(link => ReadSubmoduleAsync(parent, link.Path, names[link.Path], link.Recorded, parentMoves, cancellationToken))).ConfigureAwait(false);
        return lost.SelectMany(heads => heads).ToList();
    }

    private async Task<IReadOnlyList<SubmoduleHead>> ReadSubmoduleAsync(
        Place parent,
        string path,
        string name,
        string recorded,
        bool parentMoves,
        CancellationToken cancellationToken)
    {
        if (await FindHeadAsync(parent, path, name, cancellationToken).ConfigureAwait(false) is not var (place, sha, isDetached))
        {
            return [];
        }

        // Another commit of the parent can have another commit of the submodule.
        var moves = parentMoves || sha != recorded;
        var lost = new List<SubmoduleHead>();
        if (moves && isDetached && await IsOnlyHereAsync(parent, path, place, sha, cancellationToken).ConfigureAwait(false))
        {
            lost.Add(new SubmoduleHead(path, sha));
        }

        lost.AddRange((await ReadLostHeadsAsync(place, moves, cancellationToken).ConfigureAwait(false))
            .Select(nested => nested with { Path = $"{path}/{nested.Path}" }));
        return lost;
    }

    /// <summary>True when a move of this one submodule to the target leaves its commit with no ref. Its folder can be gone.</summary>
    internal async Task<bool> LosesHeadAsync(string repoPath, string path, string name, string target, CancellationToken cancellationToken)
    {
        var parent = new Place(repoPath, IsGitFolder: false);
        return await FindHeadAsync(parent, path, name, cancellationToken).ConfigureAwait(false) is var (place, sha, isDetached)
            && isDetached
            && sha != target
            && await IsOnlyHereAsync(parent, path, place, sha, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> IsOnlyHereAsync(Place parent, string path, Place place, string sha, CancellationToken cancellationToken) =>
        await new WorktreeOps(_runner).IsOnNoRefAsync(place.Folder, sha, place.GitOptions, cancellationToken).ConfigureAwait(false)
        && !await IsPublishedByParentAsync(_runner, parent.Folder, parent.GitOptions, path, sha, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc cref="ReadNamesAsync(Place, CancellationToken)"/>
    internal Task<IReadOnlyDictionary<string, string>> ReadNamesAsync(string repoPath, CancellationToken cancellationToken) =>
        ReadNamesAsync(new Place(repoPath, IsGitFolder: false), cancellationToken);

    /// <returns>The name of each submodule by its path.</returns>
    private async Task<IReadOnlyDictionary<string, string>> ReadNamesAsync(Place parent, CancellationToken cancellationToken)
    {
        // git reads the file from the index and then from HEAD when it is not in the folder.
        string[][] sources = !parent.IsGitFolder && File.Exists(Path.Combine(parent.Folder, ".gitmodules"))
            ? [["--file", ".gitmodules"]]
            : [["--blob", ":.gitmodules"], ["--blob", "HEAD:.gitmodules"]];
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var source in sources)
        {
            await AddNamesAsync(parent, source, names, cancellationToken).ConfigureAwait(false);
            if (names.Count > 0)
            {
                break;
            }
        }

        return names;
    }

    private async Task AddNamesAsync(Place parent, string[] source, Dictionary<string, string> names, CancellationToken cancellationToken)
    {
        const string prefix = "submodule.";
        const string suffix = ".path";
        string[] arguments = ["config", "-z", .. source, "--get-regexp", @"^submodule\..*\.path$"];
        var result = await RunAsync(
            parent,
            arguments,
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 1 },
            cancellationToken).ConfigureAwait(false);
        // Exit code 1 means no file or no submodule in it.
        if (result.ExitCode is not (0 or 1))
        {
            throw new GitException(_runner.ExecutablePath, arguments, parent.Folder, result.ExitCode, result.StandardError);
        }

        foreach (var entry in result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var end = entry.IndexOf('\n');
            if (end > prefix.Length + suffix.Length)
            {
                names[entry[(end + 1)..].TrimEnd('/')] = entry[prefix.Length..(end - suffix.Length)];
            }
        }
    }

    private async Task<(Place Place, string Sha, bool IsDetached)?> FindHeadAsync(
        Place parent,
        string path,
        string name,
        CancellationToken cancellationToken)
    {
        if (!parent.IsGitFolder)
        {
            var folder = new Place(Path.GetFullPath(Path.Combine(parent.Folder, path)), IsGitFolder: false);
            if (Path.Exists(Path.Combine(folder.Folder, ".git"))
                && await ReadHeadAsync(folder, cancellationToken).ConfigureAwait(false) is var (sha, isDetached))
            {
                return (folder, sha, isDetached);
            }
        }

        // git refuses such a name too. It could lead to a folder with a git config from the repository.
        if (name.Split('/', '\\').Contains(".."))
        {
            return null;
        }

        // The update puts the submodule back from here.
        var modules = parent.IsGitFolder
            ? "modules"
            : (await RunAsync(parent, ["rev-parse", "--git-path", "modules"], new GitOptions { BackgroundRead = true }, cancellationToken).ConfigureAwait(false))
                .StandardOutput.Trim();
        var gitFolder = new Place(Path.GetFullPath(Path.Combine(parent.Folder, modules, name)), IsGitFolder: true);
        return File.Exists(Path.Combine(gitFolder.Folder, "HEAD"))
            && await ReadHeadAsync(gitFolder, cancellationToken).ConfigureAwait(false) is var (head, detached)
            ? (gitFolder, head, detached)
            : null;
    }

    /// <returns>Null when HEAD has no commit or git cannot read it. The update cannot move such a HEAD.</returns>
    private async Task<(string Sha, bool IsDetached)?> ReadHeadAsync(Place place, CancellationToken cancellationToken)
    {
        var head = await RunAsync(
            place,
            ["rev-parse", "HEAD", "--symbolic-full-name", "HEAD"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false, NormalExitCode = 128 },
            cancellationToken).ConfigureAwait(false);
        return head.ExitCode == 0 && head.StandardOutput.Split('\n', StringSplitOptions.TrimEntries) is [var sha, var name, ..]
            ? (sha, name == "HEAD")
            : null;
    }

    private async Task<GitResult> RunAsync(Place place, IReadOnlyList<string> arguments, GitOptions options, CancellationToken cancellationToken)
    {
        await _processes.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await _runner.RunAsync(place.Folder, [.. place.GitOptions, .. arguments], options, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _processes.Release();
        }
    }

    /// <param name="IsGitFolder">True for the git folder of a submodule whose own folder is not there.</param>
    private sealed record Place(string Folder, bool IsGitFolder)
    {
        public IReadOnlyList<string> GitOptions => IsGitFolder ? InGitFolder : [];
    }
}
