using Woodpile.Git.Ops;

namespace Woodpile.Tests.Git.Ops;

public sealed class DiscardOpsPathTests
{
    [Fact]
    public void ToFullPath_NestedGitPath_JoinsWithTheDirectorySeparator() =>
        Assert.Equal(
            Path.Combine("repo", "folder", "inner.txt"),
            DiscardOps.ToFullPath("repo", "folder/inner.txt"));

    [Fact]
    public void ToFullPath_BackslashInName_KeepsItAsPartOfTheName() =>
        Assert.Equal(
            Path.Combine("repo", @"a\b"),
            DiscardOps.ToFullPath("repo", @"a\b"));

    [Fact]
    public void ToFullPath_FolderAndBackslashInName_KeepsBoth() =>
        Assert.Equal(
            Path.Combine("repo", "folder", @"a\b"),
            DiscardOps.ToFullPath("repo", @"folder/a\b"));
}
