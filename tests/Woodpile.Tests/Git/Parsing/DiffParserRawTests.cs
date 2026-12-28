using Woodpile.Git.Model;
using Woodpile.Git.Parsing;

namespace Woodpile.Tests.Git.Parsing;

public sealed class DiffParserRawTests
{
    [Fact]
    public void ParseRaw_ReadsFullIdsAndModesForRenameCopyDeleteAndTypeChange()
    {
        var a = new string('a', 40);
        var b = new string('b', 40);
        var c = new string('c', 40);
        var d = new string('d', 40);
        var e = new string('e', 40);
        var f = new string('f', 40);
        var g = new string('g', 40);
        var output = string.Join(
            '\0',
            $":100644 100644 {a} {b} R100", "old name.txt", "new name.txt",
            $":100644 100644 {c} {d} C050", "source.txt", "copy.txt",
            $":100755 000000 {e} {new string('0', 40)} D", "gone.sh",
            $":100644 120000 {f} {g} T", "link",
            string.Empty);

        var changes = DiffParser.ParseRaw(output);

        Assert.Equal(4, changes.Count);
        Assert.Equal(
            new FileChange("new name.txt", "old name.txt", FileChangeStatus.Renamed, false)
            {
                OldOid = a,
                NewOid = b,
                OldMode = "100644",
                NewMode = "100644",
            },
            changes[0]);
        Assert.Equal(
            new FileChange("copy.txt", "source.txt", FileChangeStatus.Copied, false)
            {
                OldOid = c,
                NewOid = d,
                OldMode = "100644",
                NewMode = "100644",
            },
            changes[1]);
        Assert.Equal(
            new FileChange("gone.sh", null, FileChangeStatus.Deleted, false)
            {
                OldOid = e,
                NewOid = null,
                OldMode = "100755",
                NewMode = null,
            },
            changes[2]);
        Assert.Equal(
            new FileChange("link", null, FileChangeStatus.TypeChanged, false)
            {
                OldOid = f,
                NewOid = g,
                OldMode = "100644",
                NewMode = "120000",
            },
            changes[3]);
    }
}
