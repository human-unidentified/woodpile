using Woodpile.Git.Parsing;

namespace Woodpile.Tests.Git.Parsing;

public sealed class DiffParserBlobIdTests
{
    [Theory]
    [InlineData("index 1111..2222 100644\n", "1111", "2222")]
    [InlineData("new file mode 100644\nindex 0000..2222\n", null, "2222")]
    [InlineData("deleted file mode 100644\nindex 1111..0000\n", "1111", null)]
    [InlineData("old mode 100644\nnew mode 100755\nindex 1111..2222\n", "1111", "2222")]
    [InlineData("index 1111..2222 120000\n", null, null)]
    [InlineData("index 1111..2222 160000\n", null, null)]
    [InlineData("new file mode 120000\nindex 0000..2222\n", null, null)]
    [InlineData("new file mode 160000\nindex 0000..2222\n", null, null)]
    [InlineData("similarity index 100%\nrename from a.cs\nrename to b.cs\n", null, null)]
    public void Parse_ReadsTheBlobIdsOfTextFiles(string header, string? oldId, string? newId)
    {
        var file = Assert.Single(DiffParser.Parse($"diff --git a/a.cs b/a.cs\n{header}"));

        Assert.Equal(oldId, file.OldBlobId);
        Assert.Equal(newId, file.NewBlobId);
    }
}
