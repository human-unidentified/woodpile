using System.Globalization;
using System.Text;

namespace Woodpile.App.ViewModels;

internal static class DisplayText
{
    public static string EscapeForDisplay(string value)
    {
        var needsEscape = false;
        foreach (var ch in value)
        {
            if (ch < ' ' || ch == '\u007F')
            {
                needsEscape = true;
                break;
            }
        }

        if (!needsEscape)
        {
            return value;
        }

        var builder = new StringBuilder(value.Length + 8);
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                default:
                    if (ch < ' ' || ch == '\u007F')
                    {
                        builder.Append("\\u").Append(((int)ch).ToString("X4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(ch);
                    }

                    break;
            }
        }

        return builder.ToString();
    }
}
