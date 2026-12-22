using Woodpile.Git.Model;
using Woodpile.Git.Parsing;

namespace Woodpile.Tests.Git.Parsing;

public sealed class LsTreeParserTests
{
    private const string Oid = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public void Parse_EmptyOutput_ReturnsNoEntries()
    {
        Assert.Empty(LsTreeParser.Parse(string.Empty));
    }

    [Fact]
    public void Parse_BlobTreeAndExecutable_ReadsModeKindOidAndSize()
    {
        var output = $"100644 blob {Oid}      12\tREADME.md\0"
            + $"040000 tree {Oid}       -\tsrc\0"
            + $"100755 blob {Oid}     345\trun.sh\0";

        var entries = LsTreeParser.Parse(output);

        Assert.Equal(
            [
                new TreeEntry("100644", TreeEntryKind.Blob, Oid, 12, "README.md"),
                new TreeEntry("040000", TreeEntryKind.Tree, Oid, null, "src"),
                new TreeEntry("100755", TreeEntryKind.Blob, Oid, 345, "run.sh"),
            ],
            entries);
    }

    [Fact]
    public void Parse_SpacesAndCyrillicInName_KeepsName()
    {
        var entries = LsTreeParser.Parse($"100644 blob {Oid}       3\tмой файл (1).txt\0");

        Assert.Equal("мой файл (1).txt", Assert.Single(entries).Name);
    }

    [Fact]
    public void Parse_TabAndQuoteInName_KeepsNameRaw()
    {
        var entries = LsTreeParser.Parse($"100644 blob {Oid}       3\ta\tb\"c\"\0");

        Assert.Equal("a\tb\"c\"", Assert.Single(entries).Name);
    }

    [Fact]
    public void Parse_Symlink_HasSymlinkKind()
    {
        var entry = Assert.Single(LsTreeParser.Parse($"120000 blob {Oid}       9\tlink\0"));

        Assert.Equal(TreeEntryKind.Symlink, entry.Kind);
        Assert.Equal(9, entry.Size);
    }

    [Fact]
    public void Parse_Submodule_HasSubmoduleKindAndNoSize()
    {
        var entry = Assert.Single(LsTreeParser.Parse($"160000 commit {Oid}       -\tvendor/lib\0"));

        Assert.Equal(TreeEntryKind.Submodule, entry.Kind);
        Assert.Null(entry.Size);
        Assert.Equal("vendor/lib", entry.Name);
    }

    [Fact]
    public void ParseRecord_NoTab_ThrowsFormatException()
    {
        Assert.Throws<FormatException>(() => LsTreeParser.ParseRecord("garbage"));
    }
}
