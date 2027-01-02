using System.Text.RegularExpressions;

namespace Woodpile.Git.Ops;

/// <summary>The changed paths of "git status --porcelain=v2 -z".</summary>
/// <param name="Changed">Paths whose content in the working copy counts.</param>
/// <param name="Unmerged">The part of <paramref name="Changed"/> that is in conflict.</param>
/// <param name="DeletedInWorktree">Tracked paths whose file was deleted without git.</param>
internal sealed partial record SnapshotStatus(
    IReadOnlyList<string> Changed,
    IReadOnlySet<string> Unmerged,
    IReadOnlySet<string> DeletedInWorktree)
{
    private const string SubmoduleMode = "160000";

    /// <summary>Windows opens another file for such a name, or git on Windows refuses the whole tree because of it.</summary>
    public static bool HasUnusableName(string path) =>
        OperatingSystem.IsWindows()
        && (DiscardCopyOps.FindAnotherNameOnWindows([path]) is not null || path.Split('/').Any(DeviceName().IsMatch));

    // git also refuses a device name with an extension, for example "aux.txt".
    [GeneratedRegex(@"^(con|conin\$|conout\$|prn|aux|nul|com[0-9]|lpt[0-9]) *(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DeviceName();

    public static SnapshotStatus Parse(string output)
    {
        var changed = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var unmerged = new HashSet<string>(StringComparer.Ordinal);
        var deleted = new HashSet<string>(StringComparer.Ordinal);
        var tokens = output.Split('\0');
        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            if (token.Length < 3)
            {
                continue;
            }

            string path;
            switch (token[0])
            {
                case '1' or '2':
                    // "1 XY sub mH mI mW hH hI path", and "2" has a score before the path.
                    var isRename = token[0] == '2';
                    var fields = token.Split(' ', isRename ? 10 : 9);
                    if (isRename)
                    {
                        // The old path is the next token.
                        i++;
                    }

                    if (fields[5] == SubmoduleMode)
                    {
                        continue;
                    }

                    path = fields[^1];
                    if (fields[1][1] == 'D')
                    {
                        deleted.Add(path);
                    }

                    break;
                case 'u':
                    // "u XY sub m1 m2 m3 mW h1 h2 h3 path"
                    fields = token.Split(' ', 11);
                    if (fields[6] == SubmoduleMode)
                    {
                        continue;
                    }

                    path = fields[^1];
                    unmerged.Add(path);
                    break;
                case '?':
                    path = token[2..];
                    // A repository inside this one is a folder here, and its files are its own.
                    if (path.EndsWith('/'))
                    {
                        continue;
                    }

                    break;
                default:
                    continue;
            }

            if (seen.Add(path))
            {
                changed.Add(path);
            }
        }

        return new SnapshotStatus(changed, unmerged, deleted);
    }
}
