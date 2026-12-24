using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.Tests.Git.Ops;

public sealed class ChangedWordsTests
{
    [Theory]
    [InlineData("var count = items.Count;", "var total = items.Count;", "count", "total")]
    [InlineData("Save(note);", "Save(note, token);", "", ", token")]
    [InlineData("return a + b;", "return a - b;", "+", "-")]
    [InlineData("call(alpha, beta, gamma);", "call(alpha, delta, gamma);", "beta", "delta")]
    [InlineData("return value;\r", "return value;", "", "")]
    [InlineData("x = first_name;", "x = last_name;", "first", "last")]
    public void Compare_MarksTheChangedWords(string oldLine, string newLine, string oldMarks, string newMarks)
    {
        var parts = ChangedWords.Compare(oldLine, newLine);

        Assert.NotNull(parts);
        Assert.Equal(oldMarks, Marked(oldLine, parts.Old));
        Assert.Equal(newMarks, Marked(newLine, parts.New));
    }

    [Theory]
    [InlineData("x();", "    x();", "", "    ")]
    [InlineData("    x();", "        x();", "    ", "        ")]
    [InlineData("\tx", "                    x", "\t", "                    ")]
    public void Compare_MarksOnlyTheIndent_WhenOnlyTheIndentChanged(
        string oldLine,
        string newLine,
        string oldMarks,
        string newMarks)
    {
        var parts = ChangedWords.Compare(oldLine, newLine);

        Assert.NotNull(parts);
        Assert.Equal(oldMarks, Marked(oldLine, parts.Old));
        Assert.Equal(newMarks, Marked(newLine, parts.New));
    }

    [Theory]
    [InlineData("var count = 0;", "await store.FlushAsync(token);")]
    [InlineData("the quick brown fox", "a lazy sleeping dog")]
    [InlineData("foo(bar);", "baz(qux);")]
    public void Compare_MarksNothing_WhenLittleIsCommon(string oldLine, string newLine) =>
        Assert.Null(ChangedWords.Compare(oldLine, newLine));

    [Fact]
    public void Compare_JoinsMarksWithOneOrTwoEqualCharactersBetween()
    {
        const string newLine = "keep this text: aa, bb;";

        var parts = ChangedWords.Compare("keep this text: xx, yy;", newLine);

        Assert.NotNull(parts);
        Assert.Equal("aa, bb", Marked(newLine, parts.New));
    }

    [Theory]
    [InlineData("say \U0001F600 now", "say \U0001F601 now", "\U0001F601")]
    [InlineData("say cafe now", "say cafe\u0301 now", "cafe\u0301")]
    [InlineData("name = \u5C71\u7530;", "name = \u9234\u6728;", "\u9234\u6728")]
    [InlineData("writes \U0001F469\u200D\U0001F4BB books", "writes \U0001F468\u200D\U0001F4BB books", "\U0001F468\u200D\U0001F4BB")]
    public void Compare_NeverCutsACharacter(string oldLine, string newLine, string newMarks)
    {
        var parts = ChangedWords.Compare(oldLine, newLine);

        Assert.NotNull(parts);
        Assert.Equal(newMarks, Marked(newLine, parts.New));
    }

    [Fact]
    public void Compare_MarksNothing_InATooLongLine()
    {
        var line = new string('a', ChangedWords.MaxLineLength);

        Assert.NotNull(ChangedWords.Compare(line, line));
        Assert.Null(ChangedWords.Compare(line, line + "b"));
    }

    [Fact]
    public void Compare_MarksTheWholeMiddle_WhenItIsTooLargeToCompare()
    {
        var same = new string('s', 1_000);
        var oldLine = same + string.Concat(Enumerable.Repeat(".,", 450));
        var newLine = same + string.Concat(Enumerable.Repeat(";.", 450));

        var parts = ChangedWords.Compare(oldLine, newLine);

        Assert.NotNull(parts);
        Assert.Equal([new TextRange(1_000, 900)], parts.New);
    }

    [Fact]
    public void Pair_GoesByOrder_WhenTheCountsAreEqual() =>
        Assert.Equal([0, 1], ChangedWords.Pair(["one", "two"], ["three", "four"]));

    [Fact]
    public void Pair_PairsSimilarLinesInOrder_WhenTheCountsDiffer()
    {
        string[] removed = ["var alpha = 1;", "var beta = 2;"];
        string[] added = ["// a new comment", "var alpha = 10;", "Log(other);", "var beta = 20;"];

        Assert.Equal([1, 3], ChangedWords.Pair(removed, added));
        Assert.Equal([-1, 0, -1, 1], ChangedWords.Pair(added, removed));
    }

    [Fact]
    public void Pair_TakesTheMostSimilarLine_NotTheFirstSimilarOne() =>
        Assert.Equal([1], ChangedWords.Pair(["var beta = 2;"], ["var alpha = 1;", "var beta = 3;"]));

    [Fact]
    public void Pair_SkipsAPropertyThatIsInsertedAboveTheChangedOne()
    {
        string[] removed = ["public string Name { get; set; }"];
        string[] added = ["public string Title { get; set; }", "public string Name { get; init; }"];

        Assert.Equal([1], ChangedWords.Pair(removed, added));
        Assert.Equal([-1, 0], ChangedWords.Pair(added, removed));
    }

    [Fact]
    public void Compare_GivesOneMark_WhenALineHasTooManyMarks()
    {
        var few = Words(ChangedWords.MaxMarksPerLine, "aa");
        var many = Words(ChangedWords.MaxMarksPerLine + 1, "aa");

        Assert.Equal(
            ChangedWords.MaxMarksPerLine,
            ChangedWords.Compare(few, Words(ChangedWords.MaxMarksPerLine, "bb"))!.New.Count);
        var parts = ChangedWords.Compare(many, Words(ChangedWords.MaxMarksPerLine + 1, "bb"));

        Assert.NotNull(parts);
        var mark = Assert.Single(parts.New);
        Assert.Equal(many.IndexOf("aa", StringComparison.Ordinal), mark.Start);
        Assert.Equal(many.LastIndexOf("aa", StringComparison.Ordinal) + 2, mark.Start + mark.Length);

        static string Words(int count, string word) =>
            string.Concat(Enumerable.Range(0, count).Select(_ => $"same {word}; "));
    }

    [Fact]
    public void Pair_PairsNothing_InATooLargeBlock()
    {
        var lines = Enumerable.Repeat("same", ChangedWords.MaxBlockLines).ToList();

        Assert.All(ChangedWords.Pair(lines, ["same"]), pair => Assert.Equal(-1, pair));
    }

    private static string Marked(string line, IReadOnlyList<TextRange> ranges) =>
        string.Join('|', ranges.Select(range => line.Substring(range.Start, range.Length)));
}
