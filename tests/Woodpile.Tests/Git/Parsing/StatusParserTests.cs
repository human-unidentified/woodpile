using Woodpile.Git.Model;
using Woodpile.Git.Parsing;

namespace Woodpile.Tests.Git.Parsing;

public sealed class StatusParserTests
{
    private const string Sha = "0123456789abcdef0123456789abcdef01234567";

    [Theory]
    [InlineData("(initial)", true)]
    [InlineData("1234567890123456789012345678901234567890", false)]
    public void Parse_ReadsAHeadWithoutCommits(string oid, bool hasNoCommits)
    {
        var status = StatusParser.Parse($"# branch.oid {oid}\0# branch.head main\0");

        Assert.Equal(hasNoCommits, status.HasNoCommits);
    }

    [Fact]
    public void Parse_ParsesHeadersAndSimpleChanges()
    {
        var output = string.Join('\0',
            "# branch.oid " + Sha,
            "# branch.head main",
            "# branch.upstream origin/main",
            "# branch.ab +2 -5",
            "1 .M N... 100644 100644 100644 aaaa aaaa src/файл с пробелом.txt",
            "1 A. N... 000000 100644 100644 0000 bbbb added.cs");

        var status = StatusParser.Parse(output);

        Assert.Equal("main", status.Branch);
        Assert.Equal("origin/main", status.Upstream);
        Assert.Equal(2, status.Ahead);
        Assert.Equal(5, status.Behind);
        Assert.Equal(2, status.Changes.Count);

        var modified = status.Changes[0];
        Assert.Equal("src/файл с пробелом.txt", modified.Path);
        Assert.Equal(FileChangeStatus.Modified, modified.Status);
        Assert.False(modified.IsStaged);

        var added = status.Changes[1];
        Assert.Equal("added.cs", added.Path);
        Assert.Equal(FileChangeStatus.Added, added.Status);
        Assert.True(added.IsStaged);
    }

    [Fact]
    public void Parse_PartiallyStagedFile_ProducesStagedAndUnstagedChanges()
    {
        var output = string.Join('\0',
            "# branch.head main",
            "1 MM N... 100644 100644 100644 aaaa aaaa partial.cs");

        var status = StatusParser.Parse(output);

        Assert.Equal(2, status.Changes.Count);
        Assert.Contains(status.Changes, c => c.Path == "partial.cs" && c.IsStaged && c.Status == FileChangeStatus.Modified);
        Assert.Contains(status.Changes, c => c.Path == "partial.cs" && !c.IsStaged && c.Status == FileChangeStatus.Modified);
    }

    [Fact]
    public void Parse_RenameWithSpacesAndCyrillic_PreservesBothPaths()
    {
        var output = string.Join('\0',
            "# branch.head main",
            "2 R. N... 100644 100644 100644 aaaa bbbb R100 новый путь.txt",
            "старый путь.txt");

        var status = StatusParser.Parse(output);

        var change = Assert.Single(status.Changes);
        Assert.Equal("новый путь.txt", change.Path);
        Assert.Equal("старый путь.txt", change.OldPath);
        Assert.Equal(FileChangeStatus.Renamed, change.Status);
        Assert.True(change.IsStaged);
    }

    [Fact]
    public void Parse_UntrackedAndConflict()
    {
        var output = string.Join('\0',
            "# branch.head (detached)",
            "? новая папка/",
            "u UU N... 100644 100644 100644 100644 aaaa bbbb cccc conflict file.txt");

        var status = StatusParser.Parse(output, RepoState.Merging);

        Assert.Null(status.Branch);
        Assert.Equal(RepoState.Merging, status.State);
        Assert.Equal(2, status.Changes.Count);
        Assert.Contains(status.Changes, c => c.Path == "новая папка/" && c.Status == FileChangeStatus.Untracked && !c.IsStaged);
        Assert.Contains(status.Changes, c => c.Path == "conflict file.txt" && c.Status == FileChangeStatus.Unmerged);
    }
}
