using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class TextFileReaderTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-textfile-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("", new string[0])]
    [InlineData("one", new[] { "one" })]
    [InlineData("one\r\ntwo\r\n", new[] { "one", "two" })]
    [InlineData("one\n\n", new[] { "one", "" })]
    public async Task Text_GivesOneDiffLineForEachLine(string content, string[] expected)
    {
        var file = await ReadAsync(System.Text.Encoding.UTF8.GetBytes(content));

        Assert.Equal(TextFileKind.Text, file.Kind);
        Assert.Equal(expected, file.ToDiffLines(DiffLineKind.Context).Select(line => line.Text));
    }

    [Fact]
    public async Task AddedLines_HaveNumbers_AndContextLinesHaveNone()
    {
        var file = await ReadAsync("one\ntwo\n"u8.ToArray());

        Assert.Equal([1, 2], file.ToDiffLines(DiffLineKind.Added).Select(line => line.NewNo));
        Assert.All(file.ToDiffLines(DiffLineKind.Context), line => Assert.Null(line.NewNo));
    }

    [Fact]
    public async Task FileWithNul_IsBinary()
    {
        var file = await ReadAsync([1, 0, 2]);

        Assert.Equal((TextFileKind.Binary, 3L), (file.Kind, file.Size));
    }

    [Theory]
    [InlineData(1024 * 1024, "Text")]
    [InlineData(1024 * 1024 + 1, "TooLarge")]
    public async Task FileOverOneMegabyte_IsTooLarge(int length, string expected)
    {
        var file = await ReadAsync(Enumerable.Repeat((byte)'x', length).ToArray());

        Assert.Equal(expected, file.Kind.ToString());
    }

    [Fact]
    public async Task NoFile_IsMissing()
    {
        var file = await TextFileReader.ReadAsync(Path.Combine(_folder, "gone.txt"), CancellationToken.None);

        Assert.Equal(TextFileKind.Missing, file.Kind);
    }

    private Task<TextFileContent> ReadAsync(byte[] content)
    {
        var path = Path.Combine(_folder, "file.txt");
        File.WriteAllBytes(path, content);
        return TextFileReader.ReadAsync(path, CancellationToken.None);
    }
}
