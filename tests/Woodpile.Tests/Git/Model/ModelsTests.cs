using Woodpile.Git.Model;

namespace Woodpile.Tests.Git.Model;

public sealed class ModelsTests
{
    [Fact]
    public void Commit_ShortSha_ReturnsFirstSevenCharacters()
    {
        var commit = new Commit(
            "0123456789abcdef0123456789abcdef01234567",
            [],
            "Author",
            "author@example.com",
            DateTimeOffset.UnixEpoch,
            "Subject");

        Assert.Equal("0123456", commit.ShortSha);
    }

    [Fact]
    public void BlameCommit_ShortSha_ReturnsFirstSevenCharacters()
    {
        var commit = new BlameCommit(
            "0123456789abcdef0123456789abcdef01234567",
            "Author",
            "author@example.com",
            DateTimeOffset.UnixEpoch,
            "Summary",
            false,
            null,
            null,
            "a.txt");

        Assert.Equal("0123456", commit.ShortSha);
    }

    [Fact]
    public void HistoryScope_Factories_CreateExpectedScopes()
    {
        Assert.True(HistoryScope.AllBranches.All);
        Assert.Empty(HistoryScope.AllBranches.Revisions);
        var pinned = HistoryScope.AllBranches.WithRevision("abc123");
        Assert.True(pinned.All);
        Assert.Equal(["abc123"], pinned.Revisions);
        Assert.Empty(HistoryScope.AllBranches.Revisions);
    }

    [Fact]
    public void HistoryScope_ForCurrentBranch_IncludesHeadAndUpstreamOnly()
    {
        var refs = new List<RefInfo>
        {
            new("feat/sync-engine", RefKind.LocalBranch, "aaaa", Upstream: "origin/feat/sync-engine", IsCurrent: true),
            new("main", RefKind.LocalBranch, "bbbb"),
            new("origin/feat/sync-engine", RefKind.RemoteBranch, "cccc"),
        };
        var head = new HeadInfo(false, "feat/sync-engine", "aaaa");

        var scope = HistoryScope.ForCurrentBranch(refs, head);

        Assert.False(scope.All);
        Assert.Equal(["HEAD", "refs/remotes/origin/feat/sync-engine"], scope.Revisions);

        var localUpstream = HistoryScope.ForCurrentBranch(
            [
                new("topic", RefKind.LocalBranch, "aaaa", Upstream: "main", IsCurrent: true, UpstreamRef: "refs/heads/main"),
                new("main", RefKind.LocalBranch, "bbbb"),
            ],
            new HeadInfo(false, "topic", "aaaa"));
        Assert.Equal(["HEAD", "refs/heads/main"], localUpstream.Revisions);

        if (OperatingSystem.IsWindows())
        {
            var otherCase = HistoryScope.ForCurrentBranch(
                [
                    new("topic", RefKind.LocalBranch, "aaaa", IsCurrent: true, UpstreamRef: "refs/remotes/origin/Feature/b"),
                    new("origin/feature/b", RefKind.RemoteBranch, "bbbb"),
                ],
                new HeadInfo(false, "topic", "aaaa"));
            Assert.Equal(["HEAD", "refs/remotes/origin/feature/b"], otherCase.Revisions);
        }

        var detached = HistoryScope.ForCurrentBranch([new("main", RefKind.LocalBranch, "bbbb")], new HeadInfo(true, null, "cccc"));
        Assert.Equal(["HEAD"], detached.Revisions);
    }
}
