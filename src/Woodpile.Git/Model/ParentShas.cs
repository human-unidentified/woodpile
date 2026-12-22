using System.Collections;

namespace Woodpile.Git.Model;

/// <summary>Parent SHAs that compare by value, so two history rows of one commit stay equal.</summary>
public sealed class ParentShas : IReadOnlyList<string>
{
    public static readonly ParentShas Empty = new([]);

    private readonly string[] _shas;

    public ParentShas(string[] shas)
    {
        _shas = shas;
    }

    public int Count => _shas.Length;

    public string this[int index] => _shas[index];

    public IEnumerator<string> GetEnumerator() => ((IEnumerable<string>)_shas).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => _shas.GetEnumerator();

    public override bool Equals(object? obj) =>
        obj is ParentShas other && _shas.AsSpan().SequenceEqual(other._shas);

    public override int GetHashCode() => _shas.Length == 0 ? 0 : _shas[0].GetHashCode(StringComparison.Ordinal);
}
