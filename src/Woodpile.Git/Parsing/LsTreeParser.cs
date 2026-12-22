using Woodpile.Git.Model;

namespace Woodpile.Git.Parsing;

public static class LsTreeParser
{
    /// <summary>Parses the output of <c>git ls-tree -z -l</c>.</summary>
    public static IReadOnlyList<TreeEntry> Parse(string output)
    {
        var entries = new List<TreeEntry>();
        foreach (var record in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            entries.Add(ParseRecord(record));
        }

        return entries;
    }

    /// <summary>Parses one record: <c>&lt;mode&gt; &lt;type&gt; &lt;oid&gt; &lt;size&gt;&lt;TAB&gt;&lt;name&gt;</c>.</summary>
    public static TreeEntry ParseRecord(string record)
    {
        // The name is raw because of -z, so it can hold spaces, tabs and quotes. Only the first tab ends the header.
        var tab = record.IndexOf('\t');
        if (tab < 0)
        {
            throw new FormatException($"Unexpected ls-tree record: '{record}'.");
        }

        var header = record.AsSpan(0, tab).ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (header.Length != 4)
        {
            throw new FormatException($"Unexpected ls-tree record: '{record}'.");
        }

        var kind = header[1] switch
        {
            "tree" => TreeEntryKind.Tree,
            "commit" => TreeEntryKind.Submodule,
            "blob" when header[0] == "120000" => TreeEntryKind.Symlink,
            "blob" => TreeEntryKind.Blob,
            _ => throw new FormatException($"Unknown ls-tree object type '{header[1]}'."),
        };
        long? size = header[3] == "-" ? null : long.Parse(header[3], System.Globalization.CultureInfo.InvariantCulture);
        return new TreeEntry(header[0], kind, header[2], size, record[(tab + 1)..]);
    }
}
