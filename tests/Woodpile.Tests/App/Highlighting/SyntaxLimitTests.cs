using Woodpile.App.Highlighting;
using Woodpile.App.Highlighting.TextMate;

namespace Woodpile.Tests.App.Highlighting;

public sealed class SyntaxLimitTests(HighlightFixture fixture) : IClassFixture<HighlightFixture>
{
    private static readonly TimeSpan Slow = TimeSpan.FromHours(2);
    private static readonly string[] FourLines = ["class A { }", "class B { }", "class C { }", "class D { }"];

    [Fact]
    public void DefaultLimits_AreTheLimitsOfThePlan()
    {
        var limits = new SyntaxLimits();

        Assert.Equal(2_000, limits.MaxLineLength);
        Assert.Equal(10 * 1024 * 1024, limits.MaxFileBytes);
        Assert.Equal(500_000, limits.MaxLines);
        Assert.Equal(TimeSpan.FromMilliseconds(50), limits.LineTime);
        Assert.Equal(TimeSpan.FromSeconds(10), limits.FileTime);
        Assert.Equal(100, limits.MaxDepth);
        Assert.Equal(1_000_000, limits.MaxScopeData);
    }

    [Fact]
    public void LineAndFileTimeLimits_FollowTheFileSize()
    {
        var limits = new SyntaxLimits { MaxFileBytes = 2 * 1024 * 1024 };

        Assert.Equal(100_000, limits.MaxLines);
        Assert.Equal(TimeSpan.FromSeconds(2), limits.FileTime);
        Assert.Equal(3, (limits with { MaxLines = 3 }).MaxLines);
    }

    [Fact]
    public void Highlight_LineOverTheLengthLimit_HasNoColor()
    {
        var atLimit = "//" + new string('a', 1_998);
        var overLimit = atLimit + "a";

        var file = fixture.Highlight("a.cs", atLimit, overLimit + "\r", atLimit + "\r");

        Assert.False(file.Line(0).IsEmpty);
        Assert.True(file.Line(1).IsEmpty);
        Assert.False(file.Line(2).IsEmpty);
    }

    [Fact]
    public void Highlight_LongLine_IsNotParsed()
    {
        string[] lines = ["class A { }", new string(' ', 2_000) + "/* open", "class B { }"];
        var clock = new FakeClock(_ => TimeSpan.Zero);

        var file = Highlight(clock, lines);

        Assert.Equal(3, file.LineCount);
        Assert.Contains("storage.type", HighlightFixture.ScopesAt(file, lines, 2, "class"));
        Assert.Equal(4, clock.Calls);
    }

    [Fact]
    public void Highlight_LongLine_KeepsTheStateOfTheLineBefore()
    {
        string[] lines = ["/* open", new string('a', 2_000) + " */", "class A { }"];

        var file = fixture.Highlight("a.cs", lines);

        Assert.Contains("comment.block", HighlightFixture.ScopesAt(file, lines, 2, "class"));
    }

    [Fact]
    public void Highlight_FileOverTheLineLimit_HasNoColor()
    {
        var highlighter = new TextMateHighlighter(_ => { }, HighlightFixture.NoTimeLimit with { MaxLines = 3 });

        var atLimit = highlighter.Highlight("a.cs", FourLines[..3], CancellationToken.None);
        var overLimit = highlighter.Highlight("a.cs", FourLines, CancellationToken.None);

        Assert.Equal(3, atLimit.LineCount);
        Assert.Equal(0, overLimit.LineCount);
    }

    [Fact]
    public void Highlight_SlowLine_EndsTheColorsFromThatLine()
    {
        // Calls 1-4 are lines 0 and 1. Line 2 is slow in each try.
        var clock = new FakeClock(call => call >= 6 && call % 2 == 0 ? Slow : TimeSpan.Zero);

        var file = Highlight(clock, FourLines);

        Assert.Equal(2, file.LineCount);
        Assert.False(file.Line(1).IsEmpty);
        Assert.True(file.Line(2).IsEmpty);
        Assert.Equal(4 + (TextMateHighlighter.Attempts * 2), clock.Calls);
    }

    [Fact]
    public void Highlight_LineThatIsSlowOnlyOnce_KeepsTheColors()
    {
        // The first try of a line can pay for the compile of the grammar rules.
        var clock = new FakeClock(call => call == 2 ? Slow : TimeSpan.Zero);

        var file = Highlight(clock, FourLines);

        Assert.Equal(4, file.LineCount);
        Assert.False(file.Line(0).IsEmpty);
    }

    [Fact]
    public void Highlight_FileOverTheTimeLimit_KeepsTheColorsThatAreReady()
    {
        // Each line takes one second.
        var clock = new FakeClock(call => call % 2 == 0 ? TimeSpan.FromSeconds(1) : TimeSpan.Zero);
        var highlighter = new TextMateHighlighter(
            _ => { }, HighlightFixture.NoTimeLimit with { FileTime = TimeSpan.FromSeconds(3) }, clock);

        var file = highlighter.Highlight("a.cs", FourLines, CancellationToken.None);

        Assert.Equal(3, file.LineCount);
        Assert.False(file.Line(2).IsEmpty);
        Assert.Equal(6, clock.Calls);
        Assert.Equal(0, highlighter.GrammarResets);
    }

    [Fact]
    public void Highlight_LineFarOverTheTimeLimit_GetsNoSecondTry()
    {
        var clock = new FakeClock(call => call == 2 ? TimeSpan.FromHours(10) : TimeSpan.Zero);

        var file = Highlight(clock, FourLines);

        Assert.Equal(0, file.LineCount);
        Assert.Equal(2, clock.Calls);
    }

    [Theory]
    [InlineData("a.json", "[")]
    [InlineData("a.yaml", "[")]
    [InlineData("a.cs", "{")]
    public void Highlight_DeepNesting_EndsTheColorsAndDropsTheGrammar(string path, string open)
    {
        var highlighter = new TextMateHighlighter(_ => { }, HighlightFixture.NoTimeLimit);
        var lines = Enumerable.Repeat(open, 1_000).ToArray();

        var file = highlighter.Highlight(path, lines, CancellationToken.None);

        Assert.InRange(file.LineCount, 20, 100);
        Assert.All(file.Scopes, scopes => Assert.InRange(scopes.Count, 1, 100));
        Assert.Equal(1, highlighter.GrammarResets);
        Assert.Equal(1, highlighter.Highlight(path, [open], CancellationToken.None).LineCount);
    }

    [Fact]
    public void Highlight_TooMuchScopeData_EndsTheColorsAndDropsTheGrammar()
    {
        var highlighter = new TextMateHighlighter(_ => { }, HighlightFixture.NoTimeLimit with { MaxScopeData = 500 });
        var lines = Enumerable.Repeat("[", 50).ToArray();

        var file = highlighter.Highlight("a.json", lines, CancellationToken.None);

        Assert.InRange(file.LineCount, 1, 20);
        Assert.Equal(1, highlighter.GrammarResets);
    }

    [Fact]
    public void Highlight_ScopeDataOfSeveralFiles_DropsTheGrammars()
    {
        var highlighter = new TextMateHighlighter(_ => { }, HighlightFixture.NoTimeLimit with { MaxScopeData = 500 });
        string[] lines = ["class A { }"];

        var first = highlighter.Highlight("a.cs", lines, CancellationToken.None);
        Assert.Equal(0, highlighter.GrammarResets);
        for (var i = 0; i < 4; i++)
        {
            highlighter.Highlight("a.cs", lines, CancellationToken.None);
        }

        Assert.Equal(1, highlighter.GrammarResets);
        var last = highlighter.Highlight("a.cs", lines, CancellationToken.None);
        Assert.Equal(first.Line(0).ToArray(), last.Line(0).ToArray());
    }

    // Each line overflows a small stack when the library parses it on the thread of the caller.
    // A stack overflow ends the test process.
    [Theory]
    [InlineData("a.c", "#define a ", "a.b.")]
    [InlineData("a.sh", "", "<")]
    [InlineData("a.cpp", "#define a ", "{")]
    public void Highlight_BadLine_FromASmallStack_DoesNotOverflow(string path, string prefix, string unit)
    {
        var line = (prefix + string.Concat(Enumerable.Repeat(unit, 2_000)))[..2_000];
        HighlightedFile? file = null;
        var caller = new Thread(
            () => file = fixture.Highlighter.Highlight(path, [line], CancellationToken.None),
            256 * 1024);

        caller.Start();
        caller.Join();

        Assert.NotNull(file);
        Assert.Empty(fixture.Warnings);
    }

    [Fact]
    public void Highlight_ParsesOnItsOwnThread()
    {
        var parseThread = 0;
        var clock = new FakeClock(_ =>
        {
            parseThread = Environment.CurrentManagedThreadId;
            return TimeSpan.Zero;
        });

        Highlight(clock, FourLines);

        Assert.NotEqual(Environment.CurrentManagedThreadId, parseThread);
    }

    [Fact]
    public void Highlight_CancelledToken_Throws()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => fixture.Highlighter.Highlight("a.cs", FourLines, cancel.Token));
    }

    [Fact]
    public void Highlight_CancelDuringTheParse_StopsBeforeTheNextLine()
    {
        using var cancel = new CancellationTokenSource();
        var clock = new FakeClock(call =>
        {
            if (call == 3)
            {
                cancel.Cancel();
            }

            return TimeSpan.Zero;
        });
        var highlighter = new TextMateHighlighter(_ => { }, HighlightFixture.NoTimeLimit, clock);

        Assert.ThrowsAny<OperationCanceledException>(() => highlighter.Highlight("a.cs", FourLines, cancel.Token));
        Assert.Equal(4, clock.Calls);
    }

    [Fact]
    public void Highlight_ExceptionDuringTheParse_GivesPlainTextAndOneLogLine()
    {
        var warnings = new List<string>();
        var clock = new FakeClock(call => call == 3 ? throw new InvalidOperationException("broken\r\nrule") : TimeSpan.Zero);
        var highlighter = new TextMateHighlighter(warnings.Add, HighlightFixture.NoTimeLimit, clock);

        var file = highlighter.Highlight("folder/a.cs", FourLines, CancellationToken.None);

        Assert.Equal(0, file.LineCount);
        Assert.Equal("No syntax colors for a.cs (source.cs): InvalidOperationException: broken rule", Assert.Single(warnings));
    }

    private static HighlightedFile Highlight(TimeProvider clock, string[] lines) =>
        new TextMateHighlighter(_ => { }, HighlightFixture.NoTimeLimit, clock)
            .Highlight("a.cs", lines, CancellationToken.None);
}
