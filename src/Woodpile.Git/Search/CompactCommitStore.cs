using System.Globalization;
using System.Text;
using Woodpile.Git.Model;

namespace Woodpile.Git.Search;

public sealed class CompactCommitStore
{
    private const int ShaLength = 20;
    private const int Sha256Length = 32;
    private const int InitialCapacity = 1024;

    private byte[] _shas = new byte[ShaLength * InitialCapacity];
    private int[] _authorIds = new int[InitialCapacity];
    private int[] _dates = new int[InitialCapacity];
    private int[] _subjectOffsets = new int[InitialCapacity + 1];
    private byte[] _subjectBytes = new byte[64 * 1024];
    private int[] _parentOffsets = new int[InitialCapacity + 1];
    private byte[] _parentShas = new byte[ShaLength * InitialCapacity];
    private readonly Dictionary<string, int> _authorLookup = new(StringComparer.Ordinal);
    private readonly List<string> _authors = new();

    private int _count;
    private int _subjectByteCount;

    public int Count => _count;

    public void Add(ReadOnlySpan<byte> shaHex, ReadOnlySpan<byte> authorUtf8, int unixSeconds, ReadOnlySpan<byte> subjectUtf8)
    {
        if (shaHex.Length != ShaLength * 2)
        {
            throw WrongLength(shaHex.Length);
        }

        if (_count == _authorIds.Length)
        {
            GrowCommits();
        }

        var shaOffset = _count * ShaLength;
        for (var i = 0; i < ShaLength; i++)
        {
            _shas[shaOffset + i] = (byte)((HexValue(shaHex[i * 2]) << 4) | HexValue(shaHex[(i * 2) + 1]));
        }

        var author = Encoding.UTF8.GetString(authorUtf8);
        if (!_authorLookup.TryGetValue(author, out var authorId))
        {
            authorId = _authors.Count;
            _authors.Add(author);
            _authorLookup.Add(author, authorId);
        }

        _authorIds[_count] = authorId;
        _dates[_count] = unixSeconds;

        _subjectOffsets[_count] = _subjectByteCount;
        var required = _subjectByteCount + subjectUtf8.Length;
        if (required > _subjectBytes.Length)
        {
            var newSize = _subjectBytes.Length;
            while (newSize < required)
            {
                newSize *= 2;
            }

            Array.Resize(ref _subjectBytes, newSize);
        }

        subjectUtf8.CopyTo(_subjectBytes.AsSpan(_subjectByteCount));
        _subjectByteCount = required;
        _subjectOffsets[_count + 1] = _subjectByteCount;
        _parentOffsets[_count + 1] = _parentOffsets[_count];
        _count++;
    }

    public void Add(string shaHex, string author, long unixSeconds, string subject, IReadOnlyList<string>? parents = null)
    {
        if (shaHex.Length != ShaLength * 2)
        {
            throw WrongLength(shaHex.Length);
        }

        if (_count == _authorIds.Length)
        {
            GrowCommits();
        }

        var shaOffset = _count * ShaLength;
        for (var i = 0; i < ShaLength; i++)
        {
            _shas[shaOffset + i] = (byte)((HexValue((byte)shaHex[i * 2]) << 4) | HexValue((byte)shaHex[(i * 2) + 1]));
        }

        if (!_authorLookup.TryGetValue(author, out var authorId))
        {
            authorId = _authors.Count;
            _authors.Add(author);
            _authorLookup.Add(author, authorId);
        }

        _authorIds[_count] = authorId;
        _dates[_count] = (int)Math.Clamp(unixSeconds, int.MinValue, int.MaxValue);

        _subjectOffsets[_count] = _subjectByteCount;
        var required = checked(_subjectByteCount + Encoding.UTF8.GetByteCount(subject));
        if (required > _subjectBytes.Length)
        {
            var newSize = _subjectBytes.Length;
            while (newSize < required)
            {
                newSize *= 2;
            }

            Array.Resize(ref _subjectBytes, newSize);
        }

        Encoding.UTF8.GetBytes(subject, _subjectBytes.AsSpan(_subjectByteCount));
        _subjectByteCount = required;
        _subjectOffsets[_count + 1] = _subjectByteCount;
        AddParents(parents);
        _count++;
    }

    public string GetSha(int index) => ToHex(_shas.AsSpan(index * ShaLength, ShaLength));

    public ParentShas GetParents(int index)
    {
        var start = _parentOffsets[index];
        var count = _parentOffsets[index + 1] - start;
        if (count == 0)
        {
            return ParentShas.Empty;
        }

        var parents = new string[count];
        for (var i = 0; i < count; i++)
        {
            parents[i] = ToHex(_parentShas.AsSpan((start + i) * ShaLength, ShaLength));
        }

        return new ParentShas(parents);
    }

    public string GetShortSha(int index, int length = 8) // 7 chars in the history list, 8 in older spikes.
    {
        if (length < 1 || length > ShaLength * 2)
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }

        var offset = index * ShaLength;
        Span<char> chars = stackalloc char[length];
        for (var i = 0; i < length; i++)
        {
            var value = _shas[offset + (i / 2)];
            chars[i] = i % 2 == 0 ? HexChar(value >> 4) : HexChar(value & 0x0F);
        }

        return new string(chars);
    }

    public int IndexOfSha(string shaHex)
    {
        if (shaHex.Length != ShaLength * 2)
        {
            return -1;
        }

        Span<byte> target = stackalloc byte[ShaLength];
        try
        {
            for (var i = 0; i < ShaLength; i++)
            {
                target[i] = (byte)((HexValue((byte)shaHex[i * 2]) << 4) | HexValue((byte)shaHex[(i * 2) + 1]));
            }
        }
        catch (FormatException)
        {
            return -1;
        }

        for (var index = 0; index < _count; index++)
        {
            if (_shas.AsSpan(index * ShaLength, ShaLength).SequenceEqual(target))
            {
                return index;
            }
        }

        return -1;
    }

    public DateTimeOffset GetDate(int index) => DateTimeOffset.FromUnixTimeSeconds(_dates[index]);

    public string GetAuthor(int index) => _authors[_authorIds[index]];

    public string GetSubject(int index)
    {
        var start = _subjectOffsets[index];
        var length = _subjectOffsets[index + 1] - start;
        return Encoding.UTF8.GetString(_subjectBytes, start, length);
    }

    public string GetDateText(int index) =>
        GetDate(index)
            .ToLocalTime()
            .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private void GrowCommits()
    {
        var newCapacity = _authorIds.Length * 2;
        Array.Resize(ref _shas, ShaLength * newCapacity);
        Array.Resize(ref _authorIds, newCapacity);
        Array.Resize(ref _dates, newCapacity);
        Array.Resize(ref _subjectOffsets, newCapacity + 1);
        Array.Resize(ref _parentOffsets, newCapacity + 1);
        // Most commits have one parent, some have two.
        Array.Resize(ref _parentShas, Math.Max(_parentShas.Length, newCapacity * ShaLength / 8 * 9));
    }

    private void AddParents(IReadOnlyList<string>? parents)
    {
        var next = _parentOffsets[_count];
        foreach (var parent in parents ?? [])
        {
            if (parent.Length != ShaLength * 2)
            {
                throw WrongLength(parent.Length);
            }

            if ((next + 1) * ShaLength > _parentShas.Length)
            {
                Array.Resize(ref _parentShas, _parentShas.Length * 2);
            }

            for (var i = 0; i < ShaLength; i++)
            {
                _parentShas[(next * ShaLength) + i] =
                    (byte)((HexValue((byte)parent[i * 2]) << 4) | HexValue((byte)parent[(i * 2) + 1]));
            }

            next++;
        }

        _parentOffsets[_count + 1] = next;
    }

    private static Exception WrongLength(int length) =>
        length == Sha256Length * 2
            ? new Sha256NotSupportedException()
            : new FormatException("Expected a 40-character hexadecimal SHA.");

    private static string ToHex(ReadOnlySpan<byte> sha)
    {
        Span<char> chars = stackalloc char[ShaLength * 2];
        for (var i = 0; i < ShaLength; i++)
        {
            chars[i * 2] = HexChar(sha[i] >> 4);
            chars[(i * 2) + 1] = HexChar(sha[i] & 0x0F);
        }

        return new string(chars);
    }

    private static byte HexValue(byte value)
    {
        if (value is >= (byte)'0' and <= (byte)'9')
        {
            return (byte)(value - '0');
        }

        if (value is >= (byte)'a' and <= (byte)'f')
        {
            return (byte)(value - 'a' + 10);
        }

        if (value is >= (byte)'A' and <= (byte)'F')
        {
            return (byte)(value - 'A' + 10);
        }

        throw new FormatException("Invalid hexadecimal character in SHA.");
    }

    private static char HexChar(int value) => (char)(value < 10 ? '0' + value : 'a' + value - 10);
}
