using Woodpile.App.Highlighting;
using Woodpile.App.Highlighting.TextMate;

namespace Woodpile.Tests.App.Highlighting;

public sealed class SyntaxThemeTests(HighlightFixture fixture) : IClassFixture<HighlightFixture>
{
    private readonly ISyntaxThemes _themes = new TextMateThemes(_ => { });

    [Fact]
    public void ColorsFor_GivesEachThemeItsColors_WithoutANewParse()
    {
        string[] lines = ["class A { } // note"];
        var file = fixture.Highlight("a.cs", lines);
        var comment = file.Line(0)[^1].ScopeId;

        var light = file.ColorsFor(_themes.Load("LightPlus")!);
        var dark = file.ColorsFor(_themes.Load("DarkPlus")!);

        Assert.Equal(file.Scopes.Count, light.Length);
        Assert.Equal(new SyntaxColor(0x00, 0x80, 0x00), light[comment]);
        Assert.Equal(new SyntaxColor(0x6A, 0x99, 0x55), dark[comment]);
    }

    // DarkPlus takes comments from its base theme, and has own rules for outer scopes.
    [Theory]
    [InlineData("source.cs|comment.block.cs", "#6A9955")]
    [InlineData("source.ts|meta.embedded.line.ts|comment.block.ts", "#6A9955")]
    [InlineData("source.cs|keyword.control.flow.return.cs", "#C586C0")]
    public void ColorOf_TakesTheInnerScopeFirst(string scopes, string expected) =>
        Assert.Equal(SyntaxColor.FromHex(expected), _themes.Load("DarkPlus")!.ColorOf(scopes.Split('|')));

    // LightPlus has the rule "source.cpp keyword.operator.new". Its base theme colors every operator "new".
    [Theory]
    [InlineData("source.cpp|keyword.operator.new.cpp", "#AF00DB")]
    [InlineData("source.cs|keyword.operator.new.cs", "#0000FF")]
    public void ColorOf_ChecksTheParentScopesOfARule(string scopes, string expected) =>
        Assert.Equal(SyntaxColor.FromHex(expected), _themes.Load("LightPlus")!.ColorOf(scopes.Split('|')));

    [Fact]
    public void ColorOf_ScopeWithNoRule_IsNull() =>
        Assert.Null(_themes.Load("DarkPlus")!.ColorOf(["source.cs", "punctuation.curlybrace.open.cs"]));

    [Fact]
    public void Load_EveryName_Works()
    {
        Assert.Contains("LightPlus", _themes.Names);
        Assert.Contains("DarkPlus", _themes.Names);
        Assert.All(_themes.Names, name => Assert.NotNull(_themes.Load(name)?.ColorOf(["comment"])));
    }

    [Theory]
    [InlineData("NoSuchTheme")]
    [InlineData("99")]
    [InlineData("")]
    public void Load_UnknownName_IsNull(string name) => Assert.Null(_themes.Load(name));

    [Theory]
    [InlineData("#102030", 0x10, 0x20, 0x30, 0xFF)]
    [InlineData("#10203040", 0x10, 0x20, 0x30, 0x40)]
    [InlineData("#abc", 0xAA, 0xBB, 0xCC, 0xFF)]
    [InlineData("#abcd", 0xAA, 0xBB, 0xCC, 0xDD)]
    public void FromHex_ReadsTheThemeFormats(string text, int red, int green, int blue, int alpha) =>
        Assert.Equal(new SyntaxColor((byte)red, (byte)green, (byte)blue, (byte)alpha), SyntaxColor.FromHex(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("red")]
    [InlineData("#12345")]
    [InlineData("#gggggg")]
    public void FromHex_OtherText_IsNull(string? text) => Assert.Null(SyntaxColor.FromHex(text));
}
