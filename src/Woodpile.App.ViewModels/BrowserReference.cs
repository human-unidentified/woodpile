using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

/// <summary>Identifies either a live named ref or a fixed commit snapshot.</summary>
public sealed record BrowserReference
{
    private BrowserReference(string value, bool isSnapshot, bool isExpression = false, string? hexPrefix = null)
    {
        Value = value;
        IsSnapshot = isSnapshot;
        IsExpression = isExpression;
        HexPrefix = hexPrefix;
    }

    public string Value { get; }

    public bool IsSnapshot { get; }

    internal bool IsExpression { get; }

    internal string? HexPrefix { get; }

    internal static BrowserReference Expression(string expression) => new(expression, isSnapshot: true, isExpression: true);

    internal static BrowserReference HexInput(string input, string prefix) => new(input, isSnapshot: false, hexPrefix: prefix);

    internal static BrowserReference FromInitialReference(string reference)
    {
        if (reference.StartsWith("refs/", StringComparison.Ordinal))
        {
            return Named(reference);
        }

        return reference.Length is 40 or 64 && reference.All(Uri.IsHexDigit)
            ? HexInput(reference, reference)
            : Named($"refs/heads/{reference}");
    }

    internal static BrowserReference FromHead(HeadInfo head) => head.IsDetached
        ? Snapshot(head.Sha ?? throw new InvalidOperationException("Detached HEAD has no commit."))
        : Named($"refs/heads/{head.Branch ?? throw new InvalidOperationException("HEAD has no branch.")}");

    public static BrowserReference Named(string fullName)
    {
        ArgumentException.ThrowIfNullOrEmpty(fullName);
        if (!fullName.StartsWith("refs/", StringComparison.Ordinal))
        {
            throw new ArgumentException("A named ref must have a full ref name.", nameof(fullName));
        }

        return new BrowserReference(fullName, isSnapshot: false);
    }

    public static BrowserReference Snapshot(string commitSha)
    {
        ArgumentException.ThrowIfNullOrEmpty(commitSha);
        if (commitSha.Length is not (40 or 64) || !commitSha.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("A snapshot must have a full commit object ID.", nameof(commitSha));
        }

        return new BrowserReference(commitSha.ToLowerInvariant(), isSnapshot: true);
    }
}
