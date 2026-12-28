namespace Woodpile.Git.Parsing;

public static class LastModifiedParser
{
    public static IReadOnlyDictionary<string, string> Parse(string output)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var offset = 0;
        while (offset < output.Length)
        {
            var end = output.IndexOf('\0', offset);
            if (end < 0)
            {
                throw new FormatException("Truncated last-modified output.");
            }

            var tab = output.IndexOf('\t', offset, end - offset);
            var length = tab - offset;
            if (tab < 0 || (length != 40 && length != 64) || tab + 1 == end)
            {
                throw new FormatException("Invalid last-modified record.");
            }

            var oid = output.Substring(offset, length);
            if (!oid.All(char.IsAsciiHexDigit))
            {
                throw new FormatException("Invalid last-modified object ID.");
            }

            var path = output[(tab + 1)..end];
            if (!result.TryAdd(path, oid))
            {
                throw new FormatException("Duplicate last-modified path.");
            }

            offset = end + 1;
        }

        return result;
    }
}
