using Woodpile.Git.Model;

namespace Woodpile.Git.Parsing;

public static class BranchCompareParser
{
    private const char FieldSeparator = '\x1f';

    public static (BranchCompareMarker Marker, Commit Commit) ParseRecord(string record)
    {
        if (record.Length < 2 || record[1] != FieldSeparator)
        {
            throw new FormatException("Invalid branch comparison record: expected a marker and a commit.");
        }

        var marker = record[0] switch
        {
            '<' => BranchCompareMarker.Left,
            '>' => BranchCompareMarker.Right,
            '=' => BranchCompareMarker.Equivalent,
            _ => throw new FormatException($"Invalid branch comparison marker: '{record[0]}'."),
        };
        return (marker, LogParser.ParseCommit(record[2..]));
    }
}
