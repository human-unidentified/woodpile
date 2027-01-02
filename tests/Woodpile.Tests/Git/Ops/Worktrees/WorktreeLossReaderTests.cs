using Woodpile.Git.Ops;

namespace Woodpile.Tests.Git.Ops;

public sealed class WorktreeLossReaderTests
{
    [Fact]
    public void InvalidUtf8Gitlink_IsRefusedBeforeFilesystemLookup()
    {
        byte[] entry = [.. "160000 abc 0\tlib"u8, 0xff, 0];
        var error = Assert.Throws<InvalidOperationException>(() => WorktreeLossReader.ParseGitlinks(entry));
        Assert.Contains("6C6962FF", error.Message);
        Assert.Equal(["lib\uFFFD"], WorktreeLossReader.ParseGitlinks([.. "160000 abc 0\tlib\uFFFD\0"u8]));
    }

    [Fact]
    public void EmptyDirectoryScan_ObservesCancellation()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var missing = Path.Combine(Path.GetTempPath(), "woodpile-missing-worktree");
        Assert.Throws<OperationCanceledException>(() => WorktreeLossReader.ContainsFilesOrLinks(missing, source.Token));
    }

    [Theory]
    [InlineData("name\n\n", "name\n")]
    [InlineData("name\r\n", "name\r")]
    [InlineData("name\n", "name")]
    public void LineTerminator_PreservesPathCharacters(string output, string expected) =>
        Assert.Equal(expected, WorktreeLossReader.RemoveLineTerminator(output));
}
