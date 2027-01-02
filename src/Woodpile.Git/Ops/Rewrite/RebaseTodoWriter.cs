using System.Globalization;
using Woodpile.Git.Model;
using Woodpile.Platform.Processes;

namespace Woodpile.Git.Ops;

/// <summary>Turns a <see cref="RebasePlan"/> into the todo file of "git rebase -i".</summary>
public static class RebaseTodoWriter
{
    private const int MinShaLength = 4;
    private const char DamagedCharacter = (char)0xFFFD;
    private const string LabelPrefix = "woodpile-";
    private const string SkipTestStart = "test \"$(git rev-parse ";
    private const string AmendCommand = " || git -c i18n.commitEncoding=UTF-8 commit --amend --only --allow-empty --cleanup=whitespace -F ";

    /// <param name="shownShas">The commits that the user saw, in any order.</param>
    /// <returns>Why the plan cannot run, or null.</returns>
    public static string? Validate(RebasePlan plan, IReadOnlyCollection<string> shownShas)
    {
        var planned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (plan.Steps.Any(step => !planned.Add(step.Sha)))
        {
            return "A commit is in the plan twice.";
        }

        if (!planned.SetEquals(shownShas))
        {
            return "The commits of the branch changed. Open the window again.";
        }

        var kept = plan.Steps.Where(step => step.Action != RebaseAction.Drop).ToList();
        if (kept.Count == 0)
        {
            return "Keep at least one commit.";
        }

        if (kept[0].Action == RebaseAction.Fixup)
        {
            return "The oldest commit has no previous commit to squash with.";
        }

        return kept.Select(step => step.Message is null ? null : ValidateMessage(step.Message)).FirstOrDefault(reason => reason is not null);
    }

    /// <returns>Why the text cannot be a new commit message, or null.</returns>
    public static string? ValidateMessage(string message) =>
        string.IsNullOrWhiteSpace(message) ? "Write a commit message."
        : message.Contains(DamagedCharacter) ? $"Replace every {DamagedCharacter} in the commit message."
        : null;

    /// <param name="commits">The newest first.</param>
    /// <returns>The number of the oldest commits that the plan leaves as they are. git keeps their ids.</returns>
    public static int CountUntouched(RebasePlan plan, IReadOnlyList<RebaseCommit> commits)
    {
        var count = plan.Steps.Zip(commits.Reverse())
            .TakeWhile(pair => pair.First is { Action: RebaseAction.Pick, Message: null } && pair.First.Sha == pair.Second.Sha)
            .Count();
        var next = plan.Steps.Skip(count).FirstOrDefault(step => step.Action != RebaseAction.Drop);
        return next?.Action == RebaseAction.Fixup ? count - 1 : count;
    }

    public static RebaseTodo Build(RebasePlan plan, string messageDirectory)
    {
        var directory = messageDirectory.Replace('\\', '/').TrimEnd('/');
        var lines = new List<string>();
        var files = new List<(string Path, string Text)>();
        var label = string.Empty;
        var isRoot = plan.BaseSha is null;
        for (var i = 0; i < plan.Steps.Count; i++)
        {
            var step = plan.Steps[i];
            var number = (i + 1).ToString(CultureInfo.InvariantCulture);
            if (step.Action == RebaseAction.Pick)
            {
                if (GroupHasMessage(plan.Steps, i))
                {
                    label = $"{LabelPrefix}{number}";
                    lines.Add($"label {label}");
                }
            }

            lines.Add($"{Word(step.Action)} {step.Sha}");
            if (step.Message is null || step.Action == RebaseAction.Drop)
            {
                continue;
            }

            var path = $"{directory}/{number}.txt";
            files.Add((path, step.Message));
            // If the user skips the commit on a conflict, HEAD is an older commit that must keep its own message.
            var before = $"\"$(git rev-parse refs/rewritten/{label})\"";
            // At the root, HEAD has no parent until a second commit is there: an earlier one can be skipped.
            var skipped = isRoot
                ? $"{SkipTestStart}HEAD)\" = {before}"
                : $"{SkipTestStart}-q --verify HEAD^)\" != {before}";
            lines.Add($"exec {skipped}{AmendCommand}{ShellQuote(path)}");
        }

        return new RebaseTodo(string.Concat(lines.Select(line => line + "\n")), files);
    }

    /// <summary>True for an "exec" command of <see cref="Build"/>. It changes only a message and no files.</summary>
    internal static bool IsMessageCommand(string command)
    {
        var amend = command.IndexOf(AmendCommand, StringComparison.Ordinal);
        return amend > 0
            && command.StartsWith(SkipTestStart, StringComparison.Ordinal)
            && command.IndexOfAny([';', '&', '|'], 0, amend) < 0
            && command[(amend + AmendCommand.Length)..] is ['\'', .. var path, '\'']
            && !path.Replace("'\\''", string.Empty, StringComparison.Ordinal).Contains('\'');
    }

    /// <summary>
    /// Writes the planned todo over the one that git prepared, if both have the same commits. Without this check,
    /// a commit that another program added in the meantime would disappear from the branch.
    /// </summary>
    public static bool Replace(string todoPath, string plannedPath)
    {
        var planned = File.ReadAllText(plannedPath);
        var expected = ReadCommits(planned);
        var actual = ReadCommits(File.ReadAllText(todoPath));
        if (actual.Count != expected.Count)
        {
            return false;
        }

        foreach (var shortSha in actual)
        {
            var index = shortSha.Length < MinShaLength
                ? -1
                : expected.FindIndex(sha => sha.StartsWith(shortSha, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                return false;
            }

            expected.RemoveAt(index);
        }

        File.WriteAllText(todoPath, planned, TextEncodings.Utf8NoBom);
        return true;
    }

    /// <returns>The ref of the commit before the group whose first commit stopped the rebase, or null.</returns>
    internal static string? FindStoppedGroupStart(string gitDirectory)
    {
        var done = Path.Combine(gitDirectory, "rebase-merge", "done");
        var label = File.Exists(done)
            ? File.ReadLines(done).Where(line => line.Length > 0).Reverse()
                .SkipWhile(line => line.StartsWith("pick ", StringComparison.Ordinal)).FirstOrDefault()
            : null;
        return label?.StartsWith($"label {LabelPrefix}", StringComparison.Ordinal) == true
            ? $"refs/rewritten/{label["label ".Length..].Trim()}"
            : null;
    }

    /// <summary>
    /// Makes the next commit of a group its first one. Call it when git goes on without the first commit:
    /// git would put the rest of the group into the older commit before it.
    /// </summary>
    internal static void StartGroupWithNextCommit(string gitDirectory)
    {
        var path = Path.Combine(gitDirectory, "rebase-merge", "git-rebase-todo");
        var todo = File.ReadAllText(path);
        if (todo.StartsWith("fixup ", StringComparison.Ordinal))
        {
            File.WriteAllText(path, $"pick {todo["fixup ".Length..]}", TextEncodings.Utf8NoBom);
        }
    }

    private static List<string> ReadCommits(string todo) =>
        todo.Split('\n')
            .Select(line => line.Split([' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length > 1 && parts[0] is "pick" or "p" or "fixup" or "drop")
            .Select(parts => parts[1])
            .ToList();

    private static bool GroupHasMessage(IReadOnlyList<RebaseStep> steps, int pick) =>
        steps[pick].Message is not null
        || steps.Skip(pick + 1)
            .TakeWhile(step => step.Action != RebaseAction.Pick)
            .Any(step => step.Action == RebaseAction.Fixup && step.Message is not null);

    private static string Word(RebaseAction action) => action switch
    {
        RebaseAction.Pick => "pick",
        RebaseAction.Fixup => "fixup",
        RebaseAction.Drop => "drop",
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown rebase action."),
    };

    private static string ShellQuote(string value) => $"'{value.Replace("'", "'\\''", StringComparison.Ordinal)}'";
}
