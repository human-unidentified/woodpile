using System.Globalization;
using System.Text;
using Woodpile.Git.Running;

namespace Woodpile.Git.Ops;

/// <summary>The files that the patches after the stopped one of a "git am" write.</summary>
internal sealed class AmPatchReader
{
    private readonly GitRunner _runner;

    public AmPatchReader(GitRunner runner)
    {
        _runner = runner;
    }

    /// <param name="folder">The "rebase-apply" folder of git.</param>
    public async Task<List<WrittenPath>> ReadRestAsync(string repoPath, string folder, CancellationToken cancellationToken)
    {
        var current = await ReadNumberAsync(Path.Combine(folder, "next"), cancellationToken).ConfigureAwait(false);
        var last = await ReadNumberAsync(Path.Combine(folder, "last"), cancellationToken).ConfigureAwait(false);
        var written = new List<WrittenPath>();
        if (current >= last)
        {
            return written;
        }

        var apply = await ReadApplyOptionsAsync(folder, cancellationToken).ConfigureAwait(false);
        var quotedCr = Path.Combine(folder, "quoted-cr");
        var action = File.Exists(quotedCr)
            ? (await File.ReadAllTextAsync(quotedCr, cancellationToken).ConfigureAwait(false)).Trim()
            : string.Empty;
        string[] mailinfo = action.Length > 0 ? ["mailinfo", $"--quoted-cr={action}"] : ["mailinfo"];
        var scratch = Directory.CreateTempSubdirectory("woodpile-am-").FullName;
        try
        {
            var patch = Path.Combine(scratch, "patch");
            for (var number = current + 1; number <= last; number++)
            {
                var mail = Path.Combine(folder, number.ToString("D4", CultureInfo.InvariantCulture));

                // A mail can be base64 or quoted-printable, which "git apply" cannot read.
                await _runner.RunAsync(
                    repoPath,
                    [.. mailinfo, Path.Combine(scratch, "message"), patch],
                    new GitOptions { BackgroundRead = true, StandardInput = await File.ReadAllTextAsync(mail, cancellationToken).ConfigureAwait(false) },
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                // It fails for a mail without a diff, and for a diff that "git am" cannot apply either.
                var result = await _runner.RunAsync(
                    repoPath,
                    ["apply", "--numstat", "--summary", "-z", .. apply, "--", patch],
                    new GitOptions { BackgroundRead = true, ThrowOnError = false },
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                if (result.ExitCode == 0)
                {
                    written.AddRange(Parse(result.StandardOutput));
                }
            }
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }

        return written;
    }

    // "<added>" TAB "<deleted>" TAB "<path>" NUL for each file, then the summary lines, such as " delete mode 100644 <path>".
    private static IEnumerable<WrittenPath> Parse(string output)
    {
        var records = output.Split('\0');
        var deleted = records[^1].Split('\n')
            .Select(line => line.Split(' ', 5))
            .Where(words => words is ["", "delete", "mode", _, _])
            .Select(words => words[4])
            .ToHashSet(StringComparer.Ordinal);
        return records[..^1]
            .Select(record => record.Split('\t', 3)[^1])
            .Where(path => !deleted.Contains(path))
            .Select(path => new WrittenPath(path, IsSubmodule: false, Status: 'A'));
    }

    // Only the options that change which files a patch writes.
    private static async Task<string[]> ReadApplyOptionsAsync(string folder, CancellationToken cancellationToken)
    {
        var file = Path.Combine(folder, "apply-opt");
        if (!File.Exists(file))
        {
            return [];
        }

        return Dequote(await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false))
            .Where(option => option.StartsWith("-p", StringComparison.Ordinal)
                || option.StartsWith("--directory=", StringComparison.Ordinal)
                || option.StartsWith("--exclude=", StringComparison.Ordinal)
                || option.StartsWith("--include=", StringComparison.Ordinal))
            .ToArray();
    }

    // git writes each option in single quotes, and a quote or "!" inside one as '\'' or '\!'.
    private static List<string> Dequote(string text)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        var quoted = false;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (character == '\'')
            {
                quoted = !quoted;
            }
            else if (!quoted && character == '\\' && index + 1 < text.Length)
            {
                word.Append(text[++index]);
            }
            else if (quoted || !char.IsWhiteSpace(character))
            {
                word.Append(character);
            }
            else if (word.Length > 0)
            {
                words.Add(word.ToString());
                word.Clear();
            }
        }

        if (word.Length > 0)
        {
            words.Add(word.ToString());
        }

        return words;
    }

    private static async Task<int> ReadNumberAsync(string path, CancellationToken cancellationToken) =>
        int.Parse(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
}
