using Woodpile.Git.Model;

namespace Woodpile.Git.Parsing;

public static class DiffChoice
{
    /// <summary>
    /// The diff of one path. Git can name other files first, for example the source of a copy.
    /// A change between a file and a link has two parts, which come back as one diff.
    /// </summary>
    public static DiffFile? ForPath(IReadOnlyList<DiffFile> files, string path)
    {
        var parts = files
            .Where(file => string.Equals(file.NewPath.Length > 0 ? file.NewPath : file.OldPath, path, StringComparison.Ordinal))
            .ToList();
        if (parts.Count == 0)
        {
            // A rename or copy pair names the old path only in OldPath. With status.renames=false
            // the old path is its own row, and that row must still get the diff.
            // The read stops at a file that is too large, so the diff of the path can be missing for that reason.
            return files.FirstOrDefault(file =>
                    file.OldPath.Length > 0 && string.Equals(file.OldPath, path, StringComparison.Ordinal))
                ?? files.FirstOrDefault(file => file.IsTooLarge);
        }

        if (parts.Count < 2)
        {
            return parts[0];
        }

        var removed = parts[0];
        var added = parts[1];
        return removed with
        {
            NewPath = added.NewPath,
            IsBinary = removed.IsBinary || added.IsBinary,
            IsDeletedFile = false,
            Hunks = added.IsTooLarge ? [] : [.. removed.Hunks, .. added.Hunks],
            IsTooLarge = removed.IsTooLarge || added.IsTooLarge,
            HasDecodingErrors = removed.HasDecodingErrors || added.HasDecodingErrors,
            NewBlobId = added.NewBlobId,
            NewMode = added.NewMode,
            IsTypeChange = true,
        };
    }
}
