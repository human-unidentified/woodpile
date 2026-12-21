using System.Text;

namespace Woodpile.Core.Parsing;

public static class GitQuotedPath
{
    /// <summary>Decodes a path that git wrote in C-style quotes. A path without quotes stays as it is.</summary>
    public static string Unquote(string value)
    {
        if (value.Length < 2 || value[0] != '"' || value[^1] != '"')
        {
            return value;
        }

        var bytes = new List<byte>(value.Length);
        Span<byte> buffer = stackalloc byte[4];
        var i = 1;
        var end = value.Length - 1;
        while (i < end)
        {
            var c = value[i];
            if (c != '\\' || i + 1 >= end)
            {
                AppendChar(bytes, value, ref i, buffer);
                continue;
            }

            var next = value[i + 1];
            if (next is >= '0' and <= '7')
            {
                var octal = 0;
                var digits = 0;
                i++;
                while (i < end && digits < 3 && value[i] is >= '0' and <= '7')
                {
                    octal = (octal * 8) + (value[i] - '0');
                    i++;
                    digits++;
                }

                bytes.Add((byte)octal);
                continue;
            }

            bytes.Add(next switch
            {
                'a' => 7,
                'b' => 8,
                'f' => 12,
                'n' => 10,
                'r' => 13,
                't' => 9,
                'v' => 11,
                _ => (byte)next,
            });
            i += 2;
        }

        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private static void AppendChar(List<byte> bytes, string value, ref int index, Span<byte> buffer)
    {
        var length = char.IsHighSurrogate(value[index]) && index + 1 < value.Length ? 2 : 1;
        var count = Encoding.UTF8.GetBytes(value.AsSpan(index, length), buffer);
        for (var k = 0; k < count; k++)
        {
            bytes.Add(buffer[k]);
        }

        index += length;
    }
}
