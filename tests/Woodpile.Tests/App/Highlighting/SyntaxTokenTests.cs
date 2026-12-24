namespace Woodpile.Tests.App.Highlighting;

public sealed class SyntaxTokenTests(HighlightFixture fixture) : IClassFixture<HighlightFixture>
{
    [Theory]
    [InlineData("a.cs", "class A { string s = \"text\"; } // note", "class", "text", "note")]
    [InlineData("a.ts", "const s: string = \"text\"; // note", "const", "text", "note")]
    [InlineData("a.ps1", "function Get-A { return \"text\" } # note", "function", "text", "note")]
    [InlineData("a.sh", "if true; then echo 'text'; fi # note", "then", "text", "note")]
    [InlineData("a.sql", "SELECT 'text' FROM t -- note", "SELECT", "text", "note")]
    public void Highlight_FindsKeywordStringAndComment(string path, string line, string keyword, string text, string comment)
    {
        string[] lines = [line];

        var file = fixture.Highlight(path, lines);

        Assert.Matches("keyword|storage", HighlightFixture.ScopesAt(file, lines, 0, keyword));
        Assert.Contains("string.quoted", HighlightFixture.ScopesAt(file, lines, 0, text));
        Assert.Contains("comment.line", HighlightFixture.ScopesAt(file, lines, 0, comment));
    }

    [Theory]
    [InlineData("a.json", "{ \"name\": \"text\", \"on\": true } // note", "true", "constant.language")]
    [InlineData("a.json", "{ \"name\": \"text\", \"on\": true } // note", "name", "support.type.property-name")]
    [InlineData("a.json", "{ \"name\": \"text\", \"on\": true } // note", "text", "string.quoted")]
    [InlineData("a.json", "{ \"name\": \"text\", \"on\": true } // note", "note", "comment.line")]
    [InlineData("View.axaml", "<Button Content=\"text\"/> <!-- note -->", "Button", "entity.name.tag")]
    [InlineData("View.xaml", "<Button Content=\"text\"/> <!-- note -->", "text", "string.quoted")]
    [InlineData("View.xaml", "<Button Content=\"text\"/> <!-- note -->", "note", "comment.block")]
    [InlineData("a.yaml", "on: [true, \"text\"] # note", "true", "constant.language")]
    [InlineData("a.yml", "on: [true, \"text\"] # note", "text", "string.quoted")]
    [InlineData("a.yml", "on: [true, \"text\"] # note", "note", "comment.line")]
    [InlineData("a.md", "# Title", "Title", "heading")]
    [InlineData("a.md", "Run `text` now.", "text", "markup.inline.raw.string")]
    [InlineData("a.md", "<!-- note -->", "note", "comment.block")]
    public void Highlight_FindsTheTokensOfDataAndMarkupFiles(string path, string line, string part, string scope)
    {
        string[] lines = [line];

        var file = fixture.Highlight(path, lines);

        Assert.Contains(scope, HighlightFixture.ScopesAt(file, lines, 0, part));
    }

    [Theory]
    [InlineData("a.cs", "/* one", "two */", "comment.block")]
    [InlineData("a.cs", "var s = @\"one", "two\";", "string.quoted")]
    [InlineData("a.ts", "const s = `one", "two`;", "string.template")]
    [InlineData("a.ps1", "<# one", "two #>", "comment.block")]
    [InlineData("a.sql", "/* one", "two */", "comment.block")]
    [InlineData("a.xaml", "<!-- one", "two -->", "comment.block")]
    public void Highlight_KeepsTheStateOverSeveralLines(string path, string first, string second, string scope)
    {
        string[] lines = [first, second];

        var file = fixture.Highlight(path, lines);

        Assert.Contains(scope, HighlightFixture.ScopesAt(file, lines, 1, "two"));
    }

    [Fact]
    public void Highlight_ColorsTheCodeBlockOfMarkdownAsItsLanguage()
    {
        string[] lines = ["```csharp", "public class A { }", "```"];

        var file = fixture.Highlight("a.md", lines);

        Assert.Contains("storage.modifier", HighlightFixture.ScopesAt(file, lines, 1, "public"));
    }

    [Fact]
    public void Highlight_CountsOffsetsInUtf16Units()
    {
        string[] lines = ["var я = \"😀 да\"; // 😀 нет"];

        var file = fixture.Highlight("a.cs", lines);

        var parts = file.Line(0).ToArray().Select(span => lines[0].Substring(span.Start, span.Length)).ToList();
        Assert.Contains("я", parts);
        Assert.Contains("😀 да", parts);
        Assert.Contains(" 😀 нет", parts);
    }

    [Fact]
    public void Highlight_CountsTheByteOrderMarkOfTheFirstLine()
    {
        string[] lines = ["\uFEFFname: value"];

        var file = fixture.Highlight("a.yaml", lines);

        var first = file.Line(0)[0];
        Assert.Equal("name", lines[0].Substring(first.Start, first.Length));
        Assert.Contains("entity.name.tag", HighlightFixture.ScopesAt(file, lines, 0, "name"));
    }

    [Fact]
    public void Highlight_GivesSortedSpansInsideTheLine()
    {
        string[] lines = ["    if (a) { return \"b\"; }   ", "", "}"];

        var file = fixture.Highlight("a.cs", lines);

        Assert.Equal(3, file.LineCount);
        Assert.True(file.Line(1).IsEmpty);
        var end = 0;
        foreach (var span in file.Line(0))
        {
            Assert.True(span.Start >= end && span.Length > 0);
            end = span.Start + span.Length;
        }

        Assert.True(end <= lines[0].Length);
    }

    [Fact]
    public void Highlight_GivesTheSameSpansWithAndWithoutCarriageReturns()
    {
        string[] unix = ["/* a", "b */ class C { } // d"];
        var windows = unix.Select(line => line + "\r").ToArray();

        var expected = fixture.Highlight("a.cs", unix);
        var actual = fixture.Highlight("a.cs", windows);

        Assert.Equal(expected.LineCount, actual.LineCount);
        for (var i = 0; i < unix.Length; i++)
        {
            Assert.Equal(expected.Line(i).ToArray(), actual.Line(i).ToArray());
        }
    }

    [Fact]
    public void Highlight_EmptyFile_HasNoLines()
    {
        var file = fixture.Highlight("a.cs");

        Assert.Equal(0, file.LineCount);
        Assert.True(file.Line(0).IsEmpty);
    }

    [Fact]
    public async Task Highlight_OnSeveralThreads_GivesTheSameResult()
    {
        string[] lines = Enumerable.Repeat("class A { string s = \"b\"; } // c", 200).ToArray();
        string[] paths = ["a.cs", "a.ts", "a.md", "a.ps1"];
        var expected = paths.Select(path => Text(fixture.Highlight(path, lines))).ToList();
        var highlighter = new Woodpile.App.Highlighting.TextMate.TextMateHighlighter(_ => { }, HighlightFixture.NoTimeLimit);

        var actual = await Task.WhenAll(Enumerable.Range(0, 16).Select(i => Task.Run(
            () => Text(highlighter.Highlight(paths[i % paths.Length], lines, CancellationToken.None)))));

        Assert.Equal(Enumerable.Range(0, 16).Select(i => expected[i % paths.Length]), actual);

        static string Text(Woodpile.App.Highlighting.HighlightedFile file) => string.Join(
            ';',
            Enumerable.Range(0, file.LineCount).SelectMany(i => file.Line(i).ToArray()
                .Select(span => $"{i},{span.Start},{span.Length},{string.Join(' ', file.Scopes[span.ScopeId])}")));
    }
}
