using Woodpile.Git.Parsing;

namespace Woodpile.Tests.Git.Parsing;

public sealed class OperationInfoParseTests
{
    [Theory]
    [InlineData("Merge branch 'feature/tag-filter'\n\n# Conflicts:\n#\tf.txt\n", "feature/tag-filter")]
    [InlineData("Merge branch 'feature' into main\n", "feature")]
    [InlineData("Merge remote-tracking branch 'origin/main'", "origin/main")]
    [InlineData("Merge tag 'v1.0'", "v1.0")]
    [InlineData("Merge branch 'ветка/задача'", "ветка/задача")]
    public void ParseMergeSource_KnownMessage_ReturnsName(string message, string expected)
    {
        Assert.Equal(expected, OperationInfoReader.ParseMergeSource(message));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Merge branches 'a' and 'b'")]
    [InlineData("Custom message")]
    public void ParseMergeSource_OtherMessage_ReturnsNull(string? message)
    {
        Assert.Null(OperationInfoReader.ParseMergeSource(message));
    }

    [Theory]
    [InlineData("Merge branch 'main' of https://example.com/repo.git", true)]
    [InlineData("Merge branch 'main' of https://example.com/repo.git\n\n# Conflicts:\n", true)]
    [InlineData("Merge branch 'feature' into main", false)]
    [InlineData(null, false)]
    public void IsPullMerge_DetectsTheOfUrlSuffix(string? message, bool expected)
    {
        Assert.Equal(expected, OperationInfoReader.IsPullMerge(message));
    }

    [Theory]
    [InlineData("refs/heads/feature/sync\n", "feature/sync")]
    [InlineData("detached HEAD\n", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ParseRebaseBranch_ReturnsBranchOrNull(string? headName, string? expected)
    {
        Assert.Equal(expected, OperationInfoReader.ParseRebaseBranch(headName));
    }
}
