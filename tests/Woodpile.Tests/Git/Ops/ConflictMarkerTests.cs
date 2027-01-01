using System.Text;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

public sealed class ConflictMarkerTests : IDisposable
{
    private const string Pair = "<<<<<<< HEAD\nours\n=======\ntheirs\n>>>>>>> feature\n";

    private readonly string _directory = Directory.CreateTempSubdirectory("woodpile-markers-").FullName;

    public void Dispose() => TestDirectory.Delete(_directory);

    [Theory]
    [InlineData(Pair, true)]
    [InlineData("before\n" + Pair + "after\n", true)]
    [InlineData("<<<<<<< HEAD\r\nours\r\n=======\r\ntheirs\r\n>>>>>>> feature\r\n", true)]
    [InlineData("A marker looks like <<<<<<< HEAD in prose.\n", false)]
    [InlineData("<<<<<<< HEAD\nstill editing\n>>>>>>>feature\n<<<<<<<HEAD\n", false)]
    [InlineData("<<<<<<< HEAD\nonly the start\n", false)]
    [InlineData(">>>>>>> feature\nend before start\n<<<<<<< HEAD\n", false)]
    [InlineData("", false)]
    public async Task HasConflictMarkersAsync_TextFile_ChecksStartAndEndLines(string content, bool expected)
    {
        File.WriteAllText(Path.Combine(_directory, "file.txt"), content);

        Assert.Equal(expected, await CreateOps().HasConflictMarkersAsync(_directory, "file.txt", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task HasConflictMarkersAsync_FileWithNullByte_IsTreatedAsBinary()
    {
        var content = Encoding.UTF8.GetBytes(Pair);
        File.WriteAllBytes(Path.Combine(_directory, "binary.bin"), [0, .. content]);

        Assert.False(await CreateOps().HasConflictMarkersAsync(_directory, "binary.bin", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task HasConflictMarkersAsync_FileOverFiveMegabytes_IsNotChecked()
    {
        File.WriteAllText(Path.Combine(_directory, "large.txt"), Pair + new string('x', 5 * 1024 * 1024));

        Assert.False(await CreateOps().HasConflictMarkersAsync(_directory, "large.txt", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task HasConflictMarkersAsync_MissingFile_ReturnsFalse()
    {
        Assert.False(await CreateOps().HasConflictMarkersAsync(_directory, "missing.txt", TestContext.Current.CancellationToken));
    }

    private static MergeOps CreateOps() => new(new GitRunner("git-is-not-started-by-this-check"));
}
