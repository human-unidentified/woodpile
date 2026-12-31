using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;

namespace Woodpile.Tests.App.Syntax;

public sealed class PreviewDiffLinesTests
{
    private const string Patch =
        "diff --git a/gone.cs b/gone.cs\n" +
        "deleted file mode 100644\n" +
        "index 1111111111111111111111111111111111111111..0000000000000000000000000000000000000000\n" +
        "--- a/gone.cs\n" +
        "+++ /dev/null\n" +
        "@@ -1 +0,0 @@\n" +
        "-int gone;\n" +
        "diff --git a/old name.cs b/new name.cs\n" +
        "similarity index 100%\n" +
        "rename from old name.cs\n" +
        "rename to new name.cs\n" +
        "diff --git a/logo.png b/logo.png\n" +
        "index 1111111111111111111111111111111111111111..2222222222222222222222222222222222222222 100644\n" +
        "Binary files a/logo.png and b/logo.png differ\n";

    [Fact]
    public void EachFile_HasAHeaderAndItsSource()
    {
        var (lines, files, _) = PreviewDiffLines.Build(DiffParser.Parse(Patch), "Nothing.", nameOneFile: true);

        Assert.Equal(
            ["gone.cs", "old name.cs -> new name.cs", "logo.png"],
            lines.Where(line => line.Kind == DiffLineKind.FileHeader).Select(line => line.Text));
        Assert.Equal("Renamed from old name.cs. No content changes.", lines[4].Text);
        Assert.Equal("Binary file", lines[^1].Text);
        Assert.Equal(3, files.Count);
        Assert.NotNull(files[0]!.Old);
        Assert.Null(files[0]!.New);
        Assert.Null(files[2]);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void OneFile_HasAHeaderOnlyWhenAsked(bool nameOneFile, int headers)
    {
        var parsed = DiffParser.Parse(Patch).Take(1).ToArray();

        var (lines, _, _) = PreviewDiffLines.Build(parsed, "Nothing.", nameOneFile);

        Assert.Equal(headers, lines.Count(line => line.Kind == DiffLineKind.FileHeader));
    }

    [Fact]
    public void NoFiles_GiveOneLineOfText()
    {
        var (lines, files, _) = PreviewDiffLines.Build([], "Nothing.", nameOneFile: true);

        Assert.Equal("Nothing.", Assert.Single(lines).Text);
        // Side by side shows a context line in both halves.
        Assert.Null(Assert.Single(SideBySideBuilder.Build(lines)).Right);
        Assert.Empty(files);
    }
}
