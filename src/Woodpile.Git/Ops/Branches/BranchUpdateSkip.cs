namespace Woodpile.Git.Ops;

/// <param name="NeedsAttention">True when the user must do something before the branch can move.</param>
public sealed record BranchUpdateSkip(string Reason, bool NeedsAttention);
