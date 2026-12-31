using Woodpile.Git.Model;

namespace Woodpile.Git.Parsing;

/// <summary>Reads "git diff --raw -z --no-renames --no-abbrev".</summary>
public static class RawDiffParser
{
    /// <returns>The regular files. Deleted files, symbolic links and submodules are left out.</returns>
    public static IReadOnlyList<StagedFile> ParseFiles(string output)
    {
        var fields = output.Split('\0');
        var files = new List<StagedFile>();
        for (var i = 0; i + 1 < fields.Length; i += 2)
        {
            // ":<old mode> <new mode> <old id> <new id> <status>"
            if (fields[i].Split(' ') is [_, var mode, var oldId, var newId, _]
                && mode.StartsWith("100", StringComparison.Ordinal)
                && newId.AsSpan().ContainsAnyExcept('0'))
            {
                files.Add(new StagedFile(fields[i + 1], oldId.AsSpan().ContainsAnyExcept('0') ? oldId : null, newId));
            }
        }

        return files;
    }
}
