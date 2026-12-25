using System.Text;

namespace Woodpile.Git.Parsing;

public static class GitQuotedPath
{
    /// <summary>
    /// Writes a path as git does in patch headers. A path with a double quote, a backslash or a
    /// control character becomes a C-style quoted string; any other path stays as it is.
    /// Bytes above 0x7F stay raw, as with core.quotepath=false.
    /// </summary>
    public static string Quote(string value)
    {
        if (!NeedsQuotes(value))
        {
            return value;
        }

        var quoted = new StringBuilder(value.Length + 2).Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"': quoted.Append("\\\""); break;
                case '\\': quoted.Append("\\\\"); break;
                case '\a': quoted.Append("\\a"); break;
                case '\b': quoted.Append("\\b"); break;
                case '\t': quoted.Append("\\t"); break;
                case '\n': quoted.Append("\\n"); break;
                case '\v': quoted.Append("\\v"); break;
                case '\f': quoted.Append("\\f"); break;
                case '\r': quoted.Append("\\r"); break;
                default:
                    if (c < ' ' || c == '\x7f')
                    {
                        quoted.Append('\\').Append(Convert.ToString(c, 8).PadLeft(3, '0'));
                    }
                    else
                    {
                        quoted.Append(c);
                    }

                    break;
            }
        }

        return quoted.Append('"').ToString();
    }

    private static bool NeedsQuotes(string value)
    {
        foreach (var c in value)
        {
            if (c is '"' or '\\' || c < ' ' || c == '\x7f')
            {
                return true;
            }
        }

        return false;
    }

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
