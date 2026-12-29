namespace Woodpile.Git.Model;

public sealed record BranchCompareCommit(Commit Commit, BranchCompareSide Side, bool IsEquivalent);
