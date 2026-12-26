namespace Woodpile.App.Highlighting.TextMate;

/// <summary>Gives each scope stack of one file a small id.</summary>
internal sealed class ScopeTable
{
    // The library mostly gives the same list object for the same stack, so the second lookup is rare.
    private readonly Dictionary<List<string>, ushort> _byList = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<IReadOnlyList<string>, ushort> _byContent = new(new ContentComparer());
    private readonly List<IReadOnlyList<string>> _stacks = [];

    public IReadOnlyList<IReadOnlyList<string>> Stacks => _stacks;

    /// <summary>See <see cref="SyntaxLimits.MaxScopeData"/>.</summary>
    public long DataSize { get; private set; }

    public ushort IdOf(List<string> scopes)
    {
        if (_byList.TryGetValue(scopes, out var id))
        {
            return id;
        }

        if (!_byContent.TryGetValue(scopes, out id))
        {
            id = checked((ushort)_stacks.Count);
            var stack = scopes.ToArray();
            _stacks.Add(stack);
            _byContent.Add(stack, id);
            DataSize += 32 + stack.Length;
        }

        _byList.Add(scopes, id);
        return id;
    }

    // A joined text as the key would cost kilobytes for each deep stack.
    private sealed class ContentComparer : IEqualityComparer<IReadOnlyList<string>>
    {
        public bool Equals(IReadOnlyList<string>? x, IReadOnlyList<string>? y) => x!.SequenceEqual(y!, StringComparer.Ordinal);

        public int GetHashCode(IReadOnlyList<string> stack)
        {
            var hash = new HashCode();
            for (var i = 0; i < stack.Count; i++)
            {
                hash.Add(stack[i], StringComparer.Ordinal);
            }

            return hash.ToHashCode();
        }
    }
}
