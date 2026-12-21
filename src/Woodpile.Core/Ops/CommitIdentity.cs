namespace Woodpile.Core.Ops;

public sealed record CommitIdentity(string Name, string Email)
{
    public bool IsComplete => Name.Length > 0 && Email.Length > 0;
}
