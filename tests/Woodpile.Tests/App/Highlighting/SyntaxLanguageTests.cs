using Woodpile.App.Highlighting.TextMate;

namespace Woodpile.Tests.App.Highlighting;

public sealed class SyntaxLanguageTests(HighlightFixture fixture) : IClassFixture<HighlightFixture>
{
    [Theory]
    [InlineData("src/App/Program.cs")]
    [InlineData("VIEW.AXAML")]
    [InlineData("App.csproj")]
    [InlineData("App.csproj.user")]
    [InlineData("App.config")]
    [InlineData("types.d.ts")]
    [InlineData("build.cmd")]
    [InlineData("Dockerfile")]
    [InlineData("docker/Dockerfile.linux")]
    [InlineData("Makefile")]
    [InlineData("Jenkinsfile")]
    [InlineData("Gemfile")]
    [InlineData(".gitignore")]
    [InlineData(".editorconfig")]
    [InlineData(".bashrc")]
    [InlineData(".env")]
    [InlineData("repo/.git/config")]
    public void CanHighlight_KnownName(string path) => Assert.True(fixture.Highlighter.CanHighlight(path));

    [Theory]
    [InlineData("")]
    [InlineData("LICENSE")]
    [InlineData("notes.txt")]
    [InlineData("picture.png")]
    [InlineData("go.mod")]
    [InlineData("main.kt")]
    [InlineData("config")]
    [InlineData("folder.cs/readme")]
    public void CanHighlight_UnknownName_GivesPlainTextAndNoError(string path)
    {
        Assert.False(fixture.Highlighter.CanHighlight(path));
        Assert.Equal(0, fixture.Highlight(path, "class A { }").LineCount);
        Assert.Empty(fixture.Warnings);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{ "scopeName": "source.broken", "patterns": [ { "match": "(?<" } ] }""")]
    public void Highlight_BrokenGrammar_GivesPlainTextAndOneLogLine(string grammar)
    {
        var folder = Directory.CreateTempSubdirectory("woodpile-grammar-").FullName;
        try
        {
            var package = Path.Combine(folder, "package.json");
            File.WriteAllText(package, """
                {
                  "name": "broken",
                  "contributes": {
                    "languages": [ { "id": "broken", "extensions": [ ".broken" ] } ],
                    "grammars": [ { "language": "broken", "scopeName": "source.broken", "path": "./broken.json" } ]
                  }
                }
                """);
            File.WriteAllText(Path.Combine(folder, "broken.json"), grammar);
            var warnings = new List<string>();
            var highlighter = new TextMateHighlighter(warnings.Add, HighlightFixture.NoTimeLimit, null, package);

            var first = highlighter.Highlight("a.broken", ["text"], CancellationToken.None);
            var second = highlighter.Highlight("b.broken", ["text"], CancellationToken.None);
            var other = highlighter.Highlight("a.cs", ["class A { }"], CancellationToken.None);
            highlighter.Highlight("a.json", [new string('[', 200)], CancellationToken.None);
            highlighter.Highlight("c.broken", ["text"], CancellationToken.None);

            Assert.Equal(0, first.LineCount);
            Assert.Equal(0, second.LineCount);
            Assert.Equal(1, other.LineCount);
            Assert.Contains("source.broken", Assert.Single(warnings));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
