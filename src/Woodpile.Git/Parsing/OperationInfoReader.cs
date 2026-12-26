using System.Text.RegularExpressions;
using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.Git.Parsing;

public sealed partial class OperationInfoReader
{
    private const int ShortShaLength = 7;

    private readonly GitRunner _runner;

    public OperationInfoReader(GitRunner runner)
    {
        _runner = runner;
    }

    public async Task<OperationInfo?> ReadAsync(
        string repoPath,
        RepoState state,
        string gitDir,
        CancellationToken cancellationToken = default)
    {
        switch (state)
        {
            case RepoState.Merging:
                var mergeMessage = await ReadFileAsync(Path.Combine(gitDir, "MERGE_MSG"), cancellationToken).ConfigureAwait(false);
                var mergeHead = await ReadFileAsync(Path.Combine(gitDir, "MERGE_HEAD"), cancellationToken).ConfigureAwait(false);
                var mergeSource = ParseMergeSource(mergeMessage);
                if (mergeSource is not null && IsPullMerge(mergeMessage) && !string.IsNullOrWhiteSpace(mergeHead))
                {
                    // "git pull" merges a remote branch. Its message names only the branch, so "main into main" would read wrong.
                    mergeSource = await FindRefNameAsync(repoPath, mergeHead.Trim(), preferRemote: true, cancellationToken).ConfigureAwait(false) ?? mergeSource;
                }

                return new OperationInfo(mergeSource ?? ShortSha(mergeHead), null, 0, 0);
            case RepoState.CherryPicking:
                return new OperationInfo(ShortSha(await ReadFileAsync(Path.Combine(gitDir, "CHERRY_PICK_HEAD"), cancellationToken).ConfigureAwait(false)), null, 0, 0);
            case RepoState.Reverting:
                return new OperationInfo(ShortSha(await ReadFileAsync(Path.Combine(gitDir, "REVERT_HEAD"), cancellationToken).ConfigureAwait(false)), null, 0, 0);
            case RepoState.ApplyingPatches:
                var applyState = Path.Combine(gitDir, "rebase-apply");
                return new OperationInfo(
                    null,
                    null,
                    ParseNumber(await ReadFileAsync(Path.Combine(applyState, "next"), cancellationToken).ConfigureAwait(false)),
                    ParseNumber(await ReadFileAsync(Path.Combine(applyState, "last"), cancellationToken).ConfigureAwait(false)));
            case RepoState.Rebasing:
                return await ReadRebaseAsync(repoPath, gitDir, cancellationToken).ConfigureAwait(false);
            default:
                return null;
        }
    }

    public static string? ParseMergeSource(string? mergeMessage)
    {
        if (string.IsNullOrWhiteSpace(mergeMessage))
        {
            return null;
        }

        var firstLine = mergeMessage.Trim().Split('\n')[0];
        var match = MergeSourceRegex().Match(firstLine);
        return match.Success ? match.Groups["name"].Value : null;
    }

    public static bool IsPullMerge(string? mergeMessage) =>
        mergeMessage is not null && PullMergeRegex().IsMatch(mergeMessage.Trim());

    public static string? ParseRebaseBranch(string? headName)
    {
        const string headsPrefix = "refs/heads/";
        var text = headName?.Trim();
        if (string.IsNullOrEmpty(text) || !text.StartsWith(headsPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        return text[headsPrefix.Length..];
    }

    private async Task<OperationInfo> ReadRebaseAsync(string repoPath, string gitDir, CancellationToken cancellationToken)
    {
        var mergeDir = Path.Combine(gitDir, "rebase-merge");
        var applyDir = Path.Combine(gitDir, "rebase-apply");
        var useMerge = Directory.Exists(mergeDir);
        var dir = useMerge ? mergeDir : applyDir;

        var branch = ParseRebaseBranch(await ReadFileAsync(Path.Combine(dir, "head-name"), cancellationToken).ConfigureAwait(false));
        var step = ParseNumber(await ReadFileAsync(Path.Combine(dir, useMerge ? "msgnum" : "next"), cancellationToken).ConfigureAwait(false));
        var total = ParseNumber(await ReadFileAsync(Path.Combine(dir, useMerge ? "end" : "last"), cancellationToken).ConfigureAwait(false));
        var onto = (await ReadFileAsync(Path.Combine(dir, "onto"), cancellationToken).ConfigureAwait(false))?.Trim();
        var target = string.IsNullOrEmpty(onto)
            ? null
            : await FindRefNameAsync(repoPath, onto, preferRemote: true, cancellationToken).ConfigureAwait(false) ?? ShortSha(onto);
        return new OperationInfo(branch, target, step, total);
    }

    private async Task<string?> FindRefNameAsync(string repoPath, string sha, bool preferRemote, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            repoPath,
            ["for-each-ref", "--points-at", sha, "--format=%(refname)", "refs/heads", "refs/remotes"],
            new GitOptions { BackgroundRead = true, ThrowOnError = false },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            return null;
        }

        var names = result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        const string headsPrefix = "refs/heads/";
        const string remotesPrefix = "refs/remotes/";
        var local = names.FirstOrDefault(name => name.StartsWith(headsPrefix, StringComparison.Ordinal))?[headsPrefix.Length..];
        var remote = names.FirstOrDefault(name => name.StartsWith(remotesPrefix, StringComparison.Ordinal)
            && !name.EndsWith("/HEAD", StringComparison.Ordinal))?[remotesPrefix.Length..];
        return preferRemote ? remote ?? local : local ?? remote;
    }

    private static async Task<string?> ReadFileAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            return await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static int ParseNumber(string? text) =>
        int.TryParse(text?.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : 0;

    private static string? ShortSha(string? sha)
    {
        var text = sha?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        return text.Length > ShortShaLength ? text[..ShortShaLength] : text;
    }

    [GeneratedRegex(@"^Merge branch '[^']+' of ")]
    private static partial Regex PullMergeRegex();

    [GeneratedRegex(@"^Merge (?:remote-tracking branch|branch|tag|commit) '(?<name>[^']+)'")]
    private static partial Regex MergeSourceRegex();
}
