using System.Globalization;
using Woodpile.Core.Model;

namespace Woodpile.Core.Parsing;

public sealed class StashParser
{
    public static IReadOnlyList<StashEntry> ParseList(string output)
    {
        var entries = new List<StashEntry>();
        foreach (var rawRecord in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var record = rawRecord.TrimEnd('\r', '\n');
            if (record.Length == 0)
            {
                continue;
            }

            var fields = record.Split('\x1f');
            if (fields.Length < 4)
            {
                continue;
            }

            var refName = fields[0];
            var message = fields[1];
            var createdAt = long.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var unixSeconds)
                ? DateTimeOffset.FromUnixTimeSeconds(Math.Clamp(
                    unixSeconds,
                    DateTimeOffset.MinValue.ToUnixTimeSeconds(),
                    DateTimeOffset.MaxValue.ToUnixTimeSeconds()))
                : DateTimeOffset.MinValue;
            entries.Add(new StashEntry(refName, message, createdAt, fields[3]));
        }

        return entries;
    }
}
