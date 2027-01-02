using System.Text;

namespace Woodpile.Git.Ops;

/// <summary>
/// The message files of a stopped rebase, cherry-pick or revert. git commits them with a cleanup that also
/// removes the "#" lines of the original message.
/// </summary>
internal static class StoppedMessage
{
    private const string CombinationHeader = " This is a combination of ";

    // No message line starts with this character, so git removes none.
    private static readonly string[] NoCommentLines = ["-c", "core.commentChar=\x01"];

    private static readonly string[] Unchanged = ["-c", "commit.cleanup=verbatim", "-c", "commit.status=false"];

    /// <returns>The arguments that go before "cherry-pick --continue" or "revert --continue".</returns>
    public static async Task<string[]> PrepareSequencerAsync(string gitDir, CancellationToken cancellationToken)
    {
        await RemoveConflictBlockAsync(Path.Combine(gitDir, "MERGE_MSG"), cancellationToken).ConfigureAwait(false);
        return [.. NoCommentLines, .. Unchanged];
    }

    /// <returns>The arguments that go before "rebase --continue".</returns>
    public static async Task<string[]> PrepareRebaseAsync(string gitDir, CancellationToken cancellationToken)
    {
        var directory = Path.Combine(gitDir, "rebase-merge");
        // git must remove the comment lines that it adds to the message of a squash.
        if (ReadCommands(directory, "current-fixups").Concat(ReadCommands(directory, "git-rebase-todo")).Any(IsSquash))
        {
            return [];
        }

        // git leaves "message-fixup" there after the chain ends, and then a later commit must not get it.
        var fixupMessage = File.Exists(Path.Combine(directory, "current-fixups")) ? Path.Combine(directory, "message-fixup") : null;
        foreach (var path in new[] { Path.Combine(directory, "message"), Path.Combine(gitDir, "MERGE_MSG") })
        {
            // A fixup keeps this message. The others also have git's comments about the chain.
            if (File.Exists(fixupMessage) && File.Exists(path))
            {
                File.Copy(fixupMessage, path, overwrite: true);
            }
            else
            {
                await RemoveConflictBlockAsync(path, cancellationToken).ConfigureAwait(false);
            }
        }

        // Not "core.commentChar": the todo of "--rebase-merges" has "#" comments.
        return Unchanged;
    }

    /// <summary>
    /// The message file of the commit when the stopped step is the last "fixup" of its commit, or null.
    /// "git rebase --skip" removes the "#" lines of this message.
    /// </summary>
    public static string? FindMessageOfLastFixup(string gitDir)
    {
        var directory = Path.Combine(gitDir, "rebase-merge");
        var chain = ReadCommands(directory, "current-fixups");
        var next = ReadCommands(directory, "git-rebase-todo").FirstOrDefault();
        var message = Path.Combine(directory, "message-fixup");
        return chain.Count > 0
            && chain.All(IsPlainFixup)
            && !(next is not null && (next.StartsWith("fixup ", StringComparison.Ordinal) || IsSquash(next)))
            && File.Exists(message)
                ? message
                : null;
    }

    /// <summary>Removes the state of the "fixup" chain, so that git does not commit the message again.</summary>
    public static void EndFixupChain(string gitDir)
    {
        foreach (var name in new[] { "current-fixups", "message", "message-fixup", "message-squash", "amend" })
        {
            File.Delete(Path.Combine(gitDir, "rebase-merge", name));
        }

        File.Delete(Path.Combine(gitDir, "MERGE_MSG"));
    }

    /// <summary>The text without the list of conflicts that git added at its end.</summary>
    public static string RemoveConflictBlock(string text)
    {
        const string Title = " Conflicts:";
        var lines = text.Split('\n');
        var trimmed = lines.Select(line => line.TrimEnd('\r')).ToArray();
        var end = trimmed.Length;
        while (end > 0 && trimmed[end - 1].Length == 0)
        {
            end--;
        }

        var title = end - 1;
        while (title >= 0 && !trimmed[title].EndsWith(Title, StringComparison.Ordinal))
        {
            title--;
        }

        if (title < 0)
        {
            return text;
        }

        var comment = trimmed[title][..^Title.Length];
        if (comment.Length == 0 || trimmed[(title + 1)..end].Any(line => !line.StartsWith(comment + "\t", StringComparison.Ordinal)))
        {
            return text;
        }

        // With "commit.cleanup=scissors", git starts the block with this line.
        var scissors = Array.LastIndexOf(trimmed, comment + " ------------------------ >8 ------------------------", title);
        var start = scissors >= 0 ? scissors : title;
        if (start > 0 && trimmed[start - 1].Length == 0)
        {
            start--;
        }

        return string.Concat(lines[..start].Select(line => line + "\n"));
    }

    /// <summary>True for a message with git's comments about a chain of "squash" and "fixup".</summary>
    public static bool IsCombination(string text) =>
        text.Split('\n')[0].IndexOf(CombinationHeader, StringComparison.Ordinal) is > 0 and <= 2;

    private static bool IsPlainFixup(string command) =>
        command.StartsWith("fixup ", StringComparison.Ordinal) && !command.StartsWith("fixup -", StringComparison.Ordinal);

    private static bool IsSquash(string command) =>
        command.StartsWith("squash ", StringComparison.Ordinal) || command.StartsWith("s ", StringComparison.Ordinal);

    private static List<string> ReadCommands(string directory, string name)
    {
        var path = Path.Combine(directory, name);
        return File.Exists(path)
            ? File.ReadAllText(path).Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0 && !line.StartsWith('#')).ToList()
            : [];
    }

    private static async Task RemoveConflictBlockAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return;
        }

        // Latin-1 keeps every byte of a message in any encoding.
        var text = Encoding.Latin1.GetString(await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false));
        var cleaned = RemoveConflictBlock(text);
        if (cleaned != text)
        {
            await File.WriteAllBytesAsync(path, Encoding.Latin1.GetBytes(cleaned), cancellationToken).ConfigureAwait(false);
        }
    }
}
