using Woodpile.Git.Model;
using Woodpile.Git.Parsing;

namespace Woodpile.Tests.Git.Parsing;

public sealed class StatusParserSpecialCaseTests
{
    [Fact]
    public void Parse_RepositoryWithoutCommits_ReadsBranchAndUntrackedFiles()
    {
        var output = string.Join('\0',
            "# branch.oid (initial)",
            "# branch.head main",
            "1 A. N... 000000 100644 100644 0000000000000000000000000000000000000000 e69de29bb2d1d6434b8b29ae775ad8c2e48c5391 staged.txt",
            "? new.txt");

        var status = StatusParser.Parse(output);

        Assert.Equal("main", status.Branch);
        Assert.Null(status.Upstream);
        Assert.Equal(0, status.Ahead);
        Assert.Equal(0, status.Behind);
        Assert.Contains(status.Changes, c => c.Path == "staged.txt" && c.IsStaged && c.Status == FileChangeStatus.Added);
        Assert.Contains(status.Changes, c => c.Path == "new.txt" && c.Status == FileChangeStatus.Untracked);
    }

    [Fact]
    public void Parse_EmptyRepositoryWithoutChanges_HasNoChanges()
    {
        var output = string.Join('\0', "# branch.oid (initial)", "# branch.head main");

        var status = StatusParser.Parse(output);

        Assert.Equal("main", status.Branch);
        Assert.Empty(status.Changes);
    }

    [Theory]
    [InlineData("S.M.", ".M", false, FileChangeStatus.Modified)]
    [InlineData("SCM.", ".M", false, FileChangeStatus.Modified)]
    [InlineData("S.MU", ".M", false, FileChangeStatus.Modified)]
    [InlineData("S...", "M.", true, FileChangeStatus.Modified)]
    public void Parse_SubmoduleEntry_ReadsPathAndChange(string submoduleField, string xy, bool staged, FileChangeStatus expected)
    {
        var output = $"# branch.head main\01 {xy} {submoduleField} 160000 160000 160000 aaaa bbbb libs/child with space";

        var status = StatusParser.Parse(output);

        var change = Assert.Single(status.Changes);
        Assert.Equal("libs/child with space", change.Path);
        Assert.Equal(staged, change.IsStaged);
        Assert.Equal(expected, change.Status);
        Assert.True(change.IsSubmodule);
    }

    [Fact]
    public void Parse_SubmoduleRenameAndConflict_AreSubmodules()
    {
        var output = string.Join('\0',
            "2 R. S... 160000 160000 160000 aaaa aaaa R100 libs/new",
            "libs/old",
            "u UU S... 160000 160000 160000 160000 aaaa bbbb cccc libs/conflict",
            "1 .M N... 100644 100644 100644 aaaa aaaa file.txt");

        var status = StatusParser.Parse(output);

        Assert.Equal(["libs/new", "libs/conflict"], status.Changes.Where(change => change.IsSubmodule).Select(change => change.Path));
    }

    [Theory]
    [InlineData("T.", true)]
    [InlineData(".T", false)]
    public void Parse_TypeChange_ReadsTypeChangedStatus(string xy, bool staged)
    {
        var output = $"# branch.head main\01 {xy} N... 100644 120000 120000 aaaa bbbb link.txt";

        var status = StatusParser.Parse(output);

        var change = Assert.Single(status.Changes);
        Assert.Equal("link.txt", change.Path);
        Assert.Equal(FileChangeStatus.TypeChanged, change.Status);
        Assert.Equal(staged, change.IsStaged);
    }
}
