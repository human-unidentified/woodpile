using System.Text;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class BlobReaderGitTests : IDisposable
{
    private readonly TempRepo _repo = new();

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task ReadAsync_GivesTheExactBytes_AndSaysWhichBlobIsTooLarge()
    {
        _repo.Run("config", "core.autocrlf", "false");
        _repo.WriteFile("small.txt", "\uFEFFone\r\n");
        _repo.WriteFile("large.txt", new string('x', 100));
        _repo.Commit("Add files");
        string Id(string name) => _repo.Run("rev-parse", name).StandardOutput.Trim();

        var blobs = await new BlobReader(_repo.Runner).ReadAsync(
            _repo.RepoPath,
            [Id("HEAD:small.txt"), Id("HEAD:large.txt"), Id("HEAD^{tree}"), new string('1', 40)],
            maxBytes: 50);

        Assert.Equal(Encoding.UTF8.GetBytes("\uFEFFone\r\n"), blobs[0].Content);
        Assert.Equal(new Blob(null, IsTooLarge: true), blobs[1]);
        Assert.Equal(default, blobs[2]);
        Assert.Equal(default, blobs[3]);
    }
}
