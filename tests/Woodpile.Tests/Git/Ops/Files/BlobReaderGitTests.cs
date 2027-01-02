using System.Text;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class BlobReaderGitTests : IDisposable
{
    private readonly TempRepo _repo = new();

    public void Dispose() => _repo.Dispose();

    // A gc can remove an object after git gave its size. Git then sends no content.
    [Fact]
    public async Task ReadBlobAsync_OfAnObjectThatIsGone_ReadsNothingMore()
    {
        var output = new MemoryStream(Encoding.ASCII.GetBytes("aaa missing\nbbb blob 2\nhi\n"));
        var git = new BatchDialog(new MemoryStream(), output);

        var gone = await BlobReader.ReadBlobAsync(git, "contents aaa", TestContext.Current.CancellationToken);
        var next = await BlobReader.ReadBlobAsync(git, "contents bbb", TestContext.Current.CancellationToken);

        Assert.Equal(default, gone);
        Assert.Equal("hi"u8.ToArray(), next.Content);
    }

    // An option that git does not have fails as --batch-command does before git 2.36.
    [Theory]
    [InlineData("--batch-command", 1)]
    [InlineData("--no-such-option", 3)]
    public async Task ReadAsync_GivesTheExactBytes_AndSaysWhichBlobIsTooLarge(string option, int processes)
    {
        _repo.Run("config", "core.autocrlf", "false");
        _repo.WriteFile("small.txt", "\uFEFFone\r\n");
        _repo.WriteFile("large.txt", new string('x', 100));
        _repo.Commit("Add files");
        string Id(string name) => _repo.Run("rev-parse", name).StandardOutput.Trim();

        var log = new MemoryCommandLog();
        var reader = new BlobReader(new GitRunner(_repo.Runner.ExecutablePath, log)) { BatchCommandOption = option };
        string[] ids = [Id("HEAD:small.txt"), Id("HEAD:large.txt"), Id("HEAD^{tree}"), new string('1', 40)];

        var sizes = new List<long>();
        var blobs = await reader.ReadAsync(_repo.RepoPath, ids, maxBytes: 50, sizes.Add, cancellationToken: TestContext.Current.CancellationToken);
        var first = log.Entries.Count;
        await reader.ReadAsync(_repo.RepoPath, ids, maxBytes: 50, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(Encoding.UTF8.GetBytes("\uFEFFone\r\n"), blobs[0].Content);
        Assert.Equal(new Blob(null, IsTooLarge: true), blobs[1]);
        Assert.Equal(default, blobs[2]);
        Assert.Equal(default, blobs[3]);
        Assert.Equal([8, 100], sizes);
        // The old git is found once, so the second read starts no failing command.
        Assert.Equal(processes, first);
        Assert.Equal(option == "--batch-command" ? 1 : 2, log.Entries.Count - first);
    }
}
