using System.Globalization;

namespace Woodpile.Git.Running;

public readonly record struct GitVersion(int Major, int Minor, int Patch) : IComparable<GitVersion>
{
    public static bool TryParse(string? text, out GitVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var span = text.AsSpan().Trim();
        var major = 0;
        var minor = 0;
        var patch = 0;
        var count = 0;
        var index = 0;
        while (count < 3 && index < span.Length && char.IsAsciiDigit(span[index]))
        {
            var start = index;
            while (index < span.Length && char.IsAsciiDigit(span[index]))
            {
                index++;
            }

            if (!int.TryParse(span[start..index], NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                return false;
            }

            switch (count)
            {
                case 0:
                    major = number;
                    break;
                case 1:
                    minor = number;
                    break;
                default:
                    patch = number;
                    break;
            }

            count++;
            if (index >= span.Length || span[index] != '.')
            {
                break;
            }

            index++;
            if (index >= span.Length)
            {
                return false;
            }
        }

        if (count == 0)
        {
            return false;
        }

        version = new GitVersion(major, minor, patch);
        return true;
    }

    public static GitVersion Parse(string text)
    {
        if (!TryParse(text, out var version))
        {
            throw new FormatException($"Cannot parse Git version '{text}'.");
        }

        return version;
    }

    public int CompareTo(GitVersion other)
    {
        var result = Major.CompareTo(other.Major);
        if (result != 0)
        {
            return result;
        }

        result = Minor.CompareTo(other.Minor);
        if (result != 0)
        {
            return result;
        }

        return Patch.CompareTo(other.Patch);
    }

    public static bool operator <(GitVersion left, GitVersion right) => left.CompareTo(right) < 0;

    public static bool operator <=(GitVersion left, GitVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >(GitVersion left, GitVersion right) => left.CompareTo(right) > 0;

    public static bool operator >=(GitVersion left, GitVersion right) => left.CompareTo(right) >= 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}";
}
