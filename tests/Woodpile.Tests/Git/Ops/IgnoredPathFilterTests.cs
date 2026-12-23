using Woodpile.Git.Ops;

namespace Woodpile.Tests.Git.Ops;

public sealed class IgnoredPathFilterTests
{
    [Theory]
    [InlineData("bin", "bin")]
    [InlineData("bin/x.dll", "bin")]
    [InlineData("bin/Debug/net10.0/x.dll", "bin")]
    [InlineData("src/bin/x", null)]
    [InlineData("binary/x", null)]
    [InlineData("app.log", "app.log")]
    [InlineData("app.log.old", null)]
    [InlineData("src/app.log", null)]
    [InlineData("вывод/отчёт.txt", "вывод")]
    [InlineData("вывод2/отчёт.txt", null)]
    public void FindCovering_MatchesFolderPrefixesAndExactFiles(string path, string? covering)
    {
        var filter = new IgnoredPathFilter();
        filter.Add("bin");
        filter.Add("вывод");
        filter.Add("app.log");

        Assert.Equal(covering, filter.FindCovering(path));
    }

    [Theory]
    [InlineData("pkg", true)]
    [InlineData("pkg/out", true)]
    [InlineData("pkg/out/x", false)]
    [InlineData("pk", false)]
    public void HasPathAtOrUnder_FindsPathAndItsParents(string path, bool found)
    {
        var filter = new IgnoredPathFilter();
        filter.Add("pkg/out");

        Assert.Equal(found, filter.HasPathAtOrUnder(path));
    }
}
