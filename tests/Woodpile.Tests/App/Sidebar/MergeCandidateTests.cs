using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class MergeCandidateTests
{
    [Fact]
    public void From_ListsOtherLocalBranches_ThenRemoteBranches_ByName()
    {
        RefInfo[] refs =
        [
            new("origin/main", RefKind.RemoteBranch, "a1"),
            new("origin/HEAD", RefKind.RemoteBranch, "a1"),
            new("zeta", RefKind.LocalBranch, "a1"),
            new("main", RefKind.LocalBranch, "a1", IsCurrent: true),
            new("Alpha", RefKind.LocalBranch, "a1"),
            new("v1", RefKind.Tag, "a1"),
            new("origin/Beta", RefKind.RemoteBranch, "a1"),
        ];

        var candidates = MergeCandidate.From(refs, "main");

        Assert.Equal(
            [
                new MergeCandidate("Alpha", "Alpha"),
                new MergeCandidate("zeta", "zeta"),
                new MergeCandidate("Remote: origin/Beta", "origin/Beta"),
                new MergeCandidate("Remote: origin/main", "origin/main"),
            ],
            candidates);
    }
}
