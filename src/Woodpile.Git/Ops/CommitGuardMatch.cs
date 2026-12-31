namespace Woodpile.Git.Ops;

/// <summary>A secret in a text. <paramref name="Value"/> is the secret itself: never show or log it.</summary>
public readonly record struct CommitGuardMatch(string RuleId, string Value, int Line)
{
    public override string ToString() => $"{RuleId} at line {Line}";
}
