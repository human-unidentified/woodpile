using Woodpile.Git.Model;
using Woodpile.Git.Parsing;

namespace Woodpile.Tests.Git.Parsing;

public sealed class RawDiffParserTests
{
    private const string None = "0000000000000000000000000000000000000000";
    private const string Old = "1111111111111111111111111111111111111111";
    private const string New = "2222222222222222222222222222222222222222";

    [Fact]
    public void EmptyOutput_HasNoFiles() => Assert.Empty(RawDiffParser.ParseFiles(string.Empty));

    [Fact]
    public void NewAndChangedFiles_AreRead()
    {
        var output = $":000000 100644 {None} {New} A\0dir/new file.txt\0:100644 100755 {Old} {New} M\0отчёт.txt\0";

        Assert.Equal(
            [new StagedFile("dir/new file.txt", null, New), new StagedFile("отчёт.txt", Old, New)],
            RawDiffParser.ParseFiles(output));
    }

    [Fact]
    public void LinksAndSubmodules_AreLeftOut()
    {
        var output = $":000000 120000 {None} {New} A\0link\0:000000 160000 {None} {New} A\0module\0";

        Assert.Empty(RawDiffParser.ParseFiles(output));
    }
}
