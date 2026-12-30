using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Parsing;

public sealed class SubmoduleParser
{
    private readonly GitRunner _runner;

    public SubmoduleParser(GitRunner runner)
    {
        _runner = runner;
    }

    public async Task<IReadOnlyList<SubmoduleInfo>> ReadAsync(
        string repoPath,
        CancellationToken cancellationToken = default)
    {
        // On Windows, "git submodule" is a shell script that starts several processes. Without a .gitmodules
        // file there is nothing to list.
        if (!File.Exists(Path.Combine(repoPath, ".gitmodules")))
        {
            return [];
        }

        var result = await _runner.RunAsync(
            repoPath,
            ["submodule", "status", "--recursive"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return Parse(result.StandardOutput);
    }

    public static IReadOnlyList<SubmoduleInfo> Parse(string output)
    {
        var submodules = new List<SubmoduleInfo>();

        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Length == 0)
            {
                continue;
            }

            var state = line[0] switch
            {
                '+' => SubmoduleState.Modified,
                '-' => SubmoduleState.Uninitialized,
                'U' => SubmoduleState.Conflict,
                _ => SubmoduleState.Ok,
            };

            var rest = line[1..].TrimStart();
            var separator = rest.IndexOf(' ');
            if (separator < 0)
            {
                continue;
            }

            var sha = rest[..separator];
            var path = rest[(separator + 1)..];
            var suffixIndex = path.LastIndexOf(" (", StringComparison.Ordinal);
            if (suffixIndex > 0 && path.EndsWith(')'))
            {
                path = path[..suffixIndex];
            }

            submodules.Add(new SubmoduleInfo(path, sha, state));
        }

        return submodules;
    }
}
