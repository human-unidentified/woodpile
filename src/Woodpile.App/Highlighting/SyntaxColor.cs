using System.Globalization;

namespace Woodpile.App.Highlighting;

public readonly record struct SyntaxColor(byte Red, byte Green, byte Blue, byte Alpha = byte.MaxValue)
{
    /// <summary>Reads the theme formats #RGB, #RGBA, #RRGGBB and #RRGGBBAA. Alpha is last, not first.</summary>
    public static SyntaxColor? FromHex(string? text)
    {
        if (text is not ['#', .. var hex])
        {
            return null;
        }

        if (hex.Length is 3 or 4)
        {
            hex = string.Concat(hex.Select(digit => new string(digit, 2)));
        }

        if (hex.Length == 6)
        {
            hex += "FF";
        }

        return hex.Length == 8 && uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)
            ? new SyntaxColor((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value)
            : null;
    }
}
