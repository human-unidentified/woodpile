using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;

namespace Woodpile.Tests.Git.Ops;

public sealed class PatchModeTests
{
    [Fact]
    public void NewFile_KeepsItsMode()
    {
        var file = DiffParser.Parse(
            "diff --git a/run.sh b/run.sh\nnew file mode 100755\nindex 0000000..1111111\n" +
            "--- /dev/null\n+++ b/run.sh\n@@ -0,0 +1 @@\n+one\n").Single();

        Assert.Contains("\nnew file mode 100755\n", PatchBuilder.BuildHunk(file, 0));
    }

    [Fact]
    public void DeletedFile_KeepsItsMode()
    {
        var file = DiffParser.Parse(
            "diff --git a/run.sh b/run.sh\ndeleted file mode 100755\nindex 1111111..0000000\n" +
            "--- a/run.sh\n+++ /dev/null\n@@ -1 +0,0 @@\n-one\n").Single();

        Assert.Contains("\ndeleted file mode 100755\n", PatchBuilder.BuildHunk(file, 0));
    }

    [Fact]
    public void ChangedMode_IsNotTheSameContent()
    {
        const string Patch = "diff --git a/run.sh b/run.sh\nnew file mode 100644\n" +
            "--- /dev/null\n+++ b/run.sh\n@@ -0,0 +1 @@\n+one\n";
        var shown = DiffParser.Parse(Patch).Single();
        var now = DiffParser.Parse(Patch.Replace("100644", "100755", StringComparison.Ordinal)).Single();

        Assert.False(shown.HasSameContent(now));
    }

    [Fact]
    public void Link_RefusesAPartOfItsLines()
    {
        var file = DiffParser.Parse(
            "diff --git a/link b/link\nindex 1111111..2222222 120000\n--- a/link\n+++ b/link\n" +
            "@@ -1 +1 @@\n-target\n\\ No newline at end of file\n+other\n\\ No newline at end of file\n").Single();
        var added = file.Hunks[0].Lines.Count - 1;

        var error = Assert.Throws<InvalidOperationException>(
            () => PatchBuilder.Build(file, 0, new HashSet<int> { added }));

        Assert.Equal(PartialChangeOps.LinkLinesReason, error.Message);
    }
}
