using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.Highlighting;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RepoBrowserContentsSyntaxWindowTests(HeadlessApp app)
{
    private static readonly SyntaxColor Keyword = new(0x00, 0x00, 0xFF);
    private static readonly SyntaxColor Comment = new(0x80, 0x00, 0x00);

    [Fact]
    public async Task RealFile_ShowsDifferentTokenColorsInContents_NotOnlyInBlame()
    {
        using var repo = new TempRepo();
        repo.WriteFile("sample.cs",
            "// a comment about the sample\nnamespace Harbor.Notes;\npublic sealed class Sample\n{\n    private const int Limit = 42;\n}\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenAsync(driver, repo);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            await ClickTreeRowAsync(driver, browser, model, "sample.cs");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines &&
                                          model.ContentsSyntax is not null && control.ColoredTextCount > 0);
            Assert.False(control.ShowAuthorColumn);
            Assert.True(control.IsEffectivelyVisible);
            Assert.True(control.DrawnSyntaxColors.Count >= 2, "Expected at least two different token colors.");
            Assert.Contains(Keyword, control.DrawnSyntaxColors);
            var colors = control.DrawnSyntaxColors.ToArray();
            var coloredCount = control.ColoredTextCount;

            var blameHost = browser.FindControl<BlameView>("BlameHost")!;
            var blameControl = blameHost.FindControl<BlameViewControl>("BlameControl")!;
            Assert.Equal(0, blameControl.ColoredTextCount);
            WindowDriver.Press(browser, PhysicalKey.Digit3, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Blame && model.Blame is { State: BlameState.Ready });
            await driver.WaitForAsync(() => blameControl.IsEffectivelyVisible && blameControl.IsFocused);
            Assert.Equal(0, blameControl.ColoredTextCount);
            Assert.Null(model.ContentsSyntax);

            WindowDriver.Press(browser, PhysicalKey.Digit1, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Contents && !model.IsContentsLoading &&
                                          model.ContentsSyntax is not null && control.ColoredTextCount > 0);
            Assert.Contains(Keyword, control.DrawnSyntaxColors);
            Assert.True(coloredCount > 0);
            Assert.Equal(colors.Length, colors.Distinct().Count());
        });
    }

    [Fact]
    public async Task LineWithCrBeforeCrlf_IsColoredInContents()
    {
        using var repo = new TempRepo();
        repo.WriteFile("one.cs", "int only = 1;\r\r\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenAsync(driver, repo);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            await ClickTreeRowAsync(driver, browser, model, "one.cs");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines &&
                                          model.ContentsSyntax is not null);
            Assert.Equal(["int only = 1;\r"], model.ContentsLines);
            Assert.False(model.ContentsSyntax!.SpansFor(1, model.ContentsLines![0]).IsEmpty);
            await driver.WaitForAsync(() => control.ColoredTextCount > 0 && control.DrawnSyntaxColors.Count > 0);
            Assert.Contains(Keyword, control.DrawnSyntaxColors);
        });
    }

    [Fact]
    public async Task CellPath_UsesBoundedSlicesWithTabs_AndColorsFollowScrolling()
    {
        await app.RunAsync(async driver =>
        {
            var line = new string('a', 120) + "\tpublic int value;";
            var publicAt = line.IndexOf("public", StringComparison.Ordinal);
            var intAt = line.IndexOf("int", StringComparison.Ordinal);
            var syntax = CreateFileSyntax(
                [line],
                [[new SyntaxSpan((ushort)publicAt, 6, 0), new SyntaxSpan((ushort)intAt, 3, 1)]],
                "keyword", "comment");
            var control = new BlameViewControl { ShowAuthorColumn = false, Lines = [line] };
            var window = new Window { Width = 320, Height = 160, Content = control };
            try
            {
                window.Show();
                window.UpdateLayout();
                await driver.WaitForAsync(() => !control.IsMeasuringWidth && control.LineTextWidthForTests(1) > 0);
                Assert.False(control.LineUsesPixelLayoutForTests(1));
                var width = control.LineTextWidthForTests(1);
                Assert.Equal(0, control.ColoredTextCount);

                control.Syntax = syntax;
                window.UpdateLayout();
                await driver.WaitForAsync(() => control.ColoredTextCount == 0);

                control.ScrollToMatch(1, publicAt, 1);
                await driver.WaitForAsync(() => control.IsCharacterVisible(1, publicAt));
                await driver.WaitForAsync(() => control.ColoredTextCount > 0 && control.DrawnSyntaxColors.Count >= 2);
                Assert.Contains(Keyword, control.DrawnSyntaxColors);
                Assert.Contains(Comment, control.DrawnSyntaxColors);
                Assert.Equal(width, control.LineTextWidthForTests(1), 3);
                Assert.InRange(control.CachedColoredLayoutsForTests, 1, 8);

                control.ScrollToMatch(1, intAt, 1);
                await driver.WaitForAsync(() => control.IsCharacterVisible(1, intAt));
                Assert.True(control.ColoredTextCount > 0);
                Assert.Contains(Keyword, control.DrawnSyntaxColors);
                Assert.Contains(Comment, control.DrawnSyntaxColors);
            }
            finally
            {
                control.Clear();
                window.Close();
            }
        });
    }

    [Fact]
    public async Task PixelLayout_MapsSourceSpansToExpandedDisplayRanges()
    {
        await app.RunAsync(driver =>
        {
            var typeface = new Typeface("Arial");
            var measurer = new ContentsTextMeasurer(typeface, 13);

            // Tab expands to spaces by column.
            var tabbed = new ContentsLineLayout("a\tb", measurer);
            var display = BuildColored(tabbed, [new SyntaxSpan(0, 2, 1), new SyntaxSpan(2, 1, 2)], out var ranges);
            Assert.Equal("a   b", display);
            Assert.Equal([(0, 4, (ushort)1), (4, 1, (ushort)2)], ranges);

            // Control characters become \uXXXX escapes.
            var controls = new ContentsLineLayout("x\r\u0001z", measurer);
            display = BuildColored(
                controls,
                [new SyntaxSpan(0, 1, 1), new SyntaxSpan(1, 1, 2), new SyntaxSpan(2, 1, 3), new SyntaxSpan(3, 1, 4)],
                out ranges);
            Assert.Equal("x\\u000D\\u0001z", display);
            Assert.Equal([(0, 1, (ushort)1), (1, 6, (ushort)2), (7, 6, (ushort)3), (13, 1, (ushort)4)], ranges);

            // Combining marks and surrogate pairs stay whole clusters.
            var clusters = new ContentsLineLayout("e\u0301👍🏽", measurer);
            display = BuildColored(clusters, [new SyntaxSpan(0, 2, 1), new SyntaxSpan(2, 4, 2)], out ranges);
            Assert.Equal("e\u0301👍🏽", display);
            Assert.Equal([(0, 2, (ushort)1), (2, 4, (ushort)2)], ranges);
            display = BuildColored(clusters, [new SyntaxSpan(0, 1, 1)], out ranges);
            Assert.Equal("e\u0301👍🏽", display);
            Assert.Equal([(0, 2, (ushort)1)], ranges);

            // BiDi controls stay in the drawn text and keep the source indexes.
            var bidiText = "abc \u202eDEF\u202c xyz";
            var bidi = new ContentsLineLayout(bidiText, measurer);
            var defAt = bidiText.IndexOf("DEF", StringComparison.Ordinal);
            display = BuildColored(bidi, [new SyntaxSpan((ushort)defAt, 3, 1)], out ranges);
            Assert.Equal(bidi.BuildChunkDisplay(0, out _, out _), display);
            var range = Assert.Single(ranges);
            Assert.Equal("DEF", display.Substring(range.Start, range.Length));

            // A span that starts inside a grapheme takes the whole cluster.
            var mixed = new ContentsLineLayout("a\tb\u0001e\u0301", measurer);
            display = BuildColored(mixed, [new SyntaxSpan(1, 1, 1), new SyntaxSpan(2, 1, 2)], out ranges);
            Assert.Equal(mixed.BuildChunkDisplay(0, out _, out _), display);
            Assert.Equal(1, ranges.Count(item => item.ScopeId == 1));
            Assert.Equal(1, ranges.Count(item => item.ScopeId == 2));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task PixelPath_RealUnicodeLine_SearchScrollCopyAndColorsSurvive()
    {
        using var repo = new TempRepo();
        var line = "// " + new string('a', 80) + "\té e\u0301 👍 \u202eDEF\u202c " +
                   new string('b', 120) + " RIGHT_NEEDLE TAIL";
        repo.WriteFile("unicode.cs", line + "\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenAsync(driver, repo);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            var findBox = contents.FindControl<TextBox>("FindBox")!;
            await ClickTreeRowAsync(driver, browser, model, "unicode.cs");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines &&
                                          model.ContentsSyntax is not null && control.ColoredTextCount > 0);
            browser.UpdateLayout();
            Assert.True(control.LineUsesPixelLayoutForTests(1));
            Assert.NotEmpty(control.DrawnSyntaxColors);
            Assert.Contains("\u202e", control.LineDisplayForTests(1));

            WindowDriver.Press(browser, PhysicalKey.F, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.IsContentsFindVisible && findBox.IsFocused);
            findBox.Text = "RIGHT_NEEDLE";
            await driver.WaitForAsync(() => model.ContentsFindText == "RIGHT_NEEDLE");
            WindowDriver.Press(browser, PhysicalKey.Enter);
            var needleAt = line.IndexOf("RIGHT_NEEDLE", StringComparison.Ordinal);
            await driver.WaitForAsync(() => model.CurrentContentsLine == 1 && model.ContentsFindStatus == "1 of 1");
            await driver.WaitForAsync(() => control.IsCharacterVisible(1, needleAt));
            Assert.True(control.HorizontalOffset > 0);
            Assert.True(control.ColoredTextCount > 0);
            Assert.NotEmpty(control.DrawnSyntaxColors);

            control.Focus();
            WindowDriver.Press(browser, PhysicalKey.C, WindowDriver.PlatformModifier);
            var clipboard = TopLevel.GetTopLevel(browser)?.Clipboard
                ?? throw new InvalidOperationException("The headless app has no clipboard.");
            Assert.Equal(line, await clipboard.TryGetTextAsync());
            Assert.Equal([line], model.ContentsLines);
        });
    }

    [Fact]
    public async Task ThemeFontAndSettings_RedrawOrClearColors_WithoutNewReadsForTheme()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.cs", "int first = 1; // a comment\nint second = 2;\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenAsync(driver, repo);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            await ClickTreeRowAsync(driver, browser, model, "a.cs");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines &&
                                          model.ContentsSyntax is not null && control.ColoredTextCount > 0);
            Assert.Contains(Keyword, control.DrawnSyntaxColors);

            var application = Application.Current!;
            var theme = application.RequestedThemeVariant;
            try
            {
                application.RequestedThemeVariant = ThemeVariant.Dark;
                await driver.WaitForAsync(() => control.ColoredTextCount > 0 &&
                                              !control.DrawnSyntaxColors.Contains(Keyword) &&
                                              control.DrawnSyntaxColors.Count > 0);
            }
            finally
            {
                application.RequestedThemeVariant = theme;
            }

            await driver.WaitForAsync(() => control.DrawnSyntaxColors.Contains(Keyword));

            var session = driver.ViewModel.BeginSettingsPreview(null, _ => { });
            var shown = driver.ViewModel.CreateSettingsDialogResult(null);
            var reads = ColorGitCalls();
            session.Change(shown with { Syntax = shown.Syntax with { LightTheme = "AtomOneLight" } });
            await driver.WaitForAsync(() => model.ContentsSyntax is not null && control.ColoredTextCount > 0 &&
                                          !control.DrawnSyntaxColors.Contains(Keyword));
            Assert.Equal(reads, ColorGitCalls());

            session.Change(shown with { Syntax = shown.Syntax with { LightTheme = "AtomOneLight", Enabled = false } });
            await driver.WaitForAsync(() => model.ContentsSyntax is null && control.ColoredTextCount == 0);
            Assert.Equal(["int first = 1; // a comment", "int second = 2;"], model.ContentsLines);
            Assert.Equal(reads, ColorGitCalls());

            session.Cancel();
            await driver.WaitForAsync(() => model.ContentsSyntax is not null &&
                                          control.ColoredTextCount > 0 &&
                                          control.DrawnSyntaxColors.Contains(Keyword));

            var family = FindProportionalFontFamily();
            model.Diff.Font = new FontSelection(family, 13, TextWeight.Normal);
            await driver.WaitForAsync(() => control.LineUsesPixelLayoutForTests(1) &&
                                          control.ColoredTextCount > 0 &&
                                          control.DrawnSyntaxColors.Count > 0);
            Assert.Contains(Keyword, control.DrawnSyntaxColors);
        });
    }

    [Fact]
    public async Task ChangedLineFingerprint_AndLongWarningLine_StayPlain()
    {
        await app.RunAsync(async driver =>
        {
            var original = "int original = 1;";
            var syntax = CreateFileSyntax([original], [[new SyntaxSpan(0, 3, 0)]], "keyword");

            var colored = new BlameViewControl { ShowAuthorColumn = false, Lines = [original], Syntax = syntax };
            var window = new Window { Width = 500, Height = 160, Content = colored };
            try
            {
                window.Show();
                window.UpdateLayout();
                await driver.WaitForAsync(() => colored.ColoredTextCount > 0, () => "Expected colors for the original line.");
                colored.Lines = ["int changed = 1;"];
                window.UpdateLayout();
                await driver.WaitForAsync(() => colored.ColoredTextCount == 0);
                Assert.Empty(colored.DrawnSyntaxColors);

                colored.Lines = [original];
                window.UpdateLayout();
                await driver.WaitForAsync(() => colored.ColoredTextCount > 0);
                Assert.Contains(Keyword, colored.DrawnSyntaxColors);
            }
            finally
            {
                window.Close();
            }

            var longLine = new string('a', ContentsLineLayout.MaxLineChars + 10);
            var longSyntax = CreateFileSyntax([longLine], [[new SyntaxSpan(0, 5, 0)]], "keyword");
            var longControl = new BlameViewControl
            {
                ShowAuthorColumn = false,
                DiffTypeface = new Typeface(FindProportionalFontFamily()),
                Lines = [longLine],
                Syntax = longSyntax,
            };
            var longWindow = new Window { Width = 500, Height = 160, Content = longControl };
            try
            {
                longWindow.Show();
                longWindow.UpdateLayout();
                await driver.WaitForAsync(() => !longControl.IsMeasuringWidth &&
                                              longControl.MeasuredLineCountForTests == 1);
                Assert.Equal(0, longControl.ColoredTextCount);
                Assert.Empty(longControl.DrawnSyntaxColors);
                Assert.Contains("Line too long to display accurately", longControl.LineDisplayForTests(1));
            }
            finally
            {
                longControl.Clear();
                longWindow.Close();
            }
        });
    }

    [Fact]
    public async Task OpenAndClose20BrowserWindows_WithSyntaxColors_ReleasesModelsAndWrappers()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.cs", "int first = 1;\n// comment\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            _ = await driver.OpenAsync(repo, commits: 1);
            var references = new List<WeakReference>();
            for (var i = 0; i < 20; i++)
            {
                references.AddRange(await RunBrowserCycleAsync(driver));
            }

            await driver.WaitForAsync(
                () =>
                {
                    for (var attempt = 0; attempt < 3; attempt++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    return references.All(reference => !reference.IsAlive);
                },
                () => $"Still alive: {references.Count(reference => reference.IsAlive)} of {references.Count}");
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference[]> RunBrowserCycleAsync(WindowDriver driver)
    {
        driver.Press(PhysicalKey.E, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
        RepoBrowserWindow? browser = null;
        await driver.WaitForAsync(() => (browser = FindBrowser()) is { IsActive: true });
        var model = Assert.IsType<RepoBrowserViewModel>(browser!.DataContext);
        await driver.WaitForAsync(() => model.CommitSha.Length > 0 && !model.IsContentsLoading);
        var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
        var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
        await ClickTreeRowAsync(driver, browser, model, "a.cs");
        await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines &&
                                      model.ContentsSyntax is not null && control.ColoredTextCount > 0);
        var wrapper = model.ContentsSyntax!;
        var references = new[]
        {
            new WeakReference(browser),
            new WeakReference(model),
            new WeakReference(wrapper),
            new WeakReference(contents),
            new WeakReference(control),
        };

        WindowDriver.Press(browser, PhysicalKey.W, WindowDriver.PlatformModifier);
        await driver.ConfirmCloseAsync(browser);
        await driver.WaitForAsync(() => FindBrowser() is null);
        return references;
    }

    private static async Task<(RepoBrowserWindow Browser, RepoBrowserViewModel Model)> OpenAsync(
        WindowDriver driver, TempRepo repo)
    {
        await driver.OpenAsync(repo, commits: 1);
        driver.Press(PhysicalKey.E, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
        RepoBrowserWindow? browser = null;
        await driver.WaitForAsync(() => (browser = FindBrowser()) is { IsActive: true });
        var model = Assert.IsType<RepoBrowserViewModel>(browser!.DataContext);
        await driver.WaitForAsync(() => model.CommitSha.Length > 0 && !model.IsContentsLoading);
        return (browser, model);
    }

    private static async Task ClickTreeRowAsync(
        WindowDriver driver, RepoBrowserWindow browser, RepoBrowserViewModel model, string name)
    {
        var list = browser.FindControl<ListBox>("TreeList")!;
        var row = model.Rows.Cast<RepoTreeRow>().Single(entry => entry.Name == name);
        list.ScrollIntoView(row);
        list.UpdateLayout();
        var container = Assert.IsType<ListBoxItem>(list.ContainerFromItem(row));
        WindowDriver.Click(container);
        await driver.WaitForAsync(() => ReferenceEquals(model.SelectedRow, row) || model.SelectedRow?.Path == row.Path);
    }

    private static RepoBrowserWindow? FindBrowser() =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.Windows.OfType<RepoBrowserWindow>().SingleOrDefault()
            : null;

    private static string BuildColored(
        ContentsLineLayout layout,
        SyntaxSpan[] spans,
        out List<(int Start, int Length, ushort ScopeId)> ranges)
    {
        var display = layout.BuildColoredChunkDisplay(0, spans, out _, out _, out var colored);
        ranges = colored.Select(span => (span.Start, span.Length, span.ScopeId)).ToList();
        return display;
    }

    private static FileSyntax CreateFileSyntax(
        IReadOnlyList<string> lines,
        IReadOnlyList<SyntaxSpan>[] spansByLine,
        params string[] scopeNames)
    {
        var starts = new int[spansByLine.Length + 1];
        for (var i = 0; i < spansByLine.Length; i++)
        {
            starts[i + 1] = starts[i] + spansByLine[i].Count;
        }

        var scopes = scopeNames.Select(name => (IReadOnlyList<string>)new[] { name }).ToArray();
        var file = new HighlightedFile(spansByLine.SelectMany(spans => spans).ToArray(), starts, scopes);
        var colors = new SyntaxSideColors(lines, file);
        var theme = new FixedTheme();
        return new FileSyntax(colors, theme, theme);
    }

    private static string FindProportionalFontFamily()
    {
        var candidates = new List<string> { "Arial", "Segoe UI", "DejaVu Sans", "Liberation Sans" };
        candidates.AddRange(FontManager.Current.SystemFonts.Select(family => family.Name).OrderBy(name => name, StringComparer.OrdinalIgnoreCase));
        foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!FontSafety.CanLoadFamilyName(candidate))
            {
                continue;
            }

            var typeface = new Typeface(candidate);
            var narrow = new FormattedText(
                "i", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 13, Brushes.Black).WidthIncludingTrailingWhitespace;
            var wide = new FormattedText(
                "W", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 13, Brushes.Black).WidthIncludingTrailingWhitespace;
            if (Math.Abs(wide - narrow) > 0.5)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("No proportional font is available.");
    }

    private static int ColorGitCalls() => Directory
        .EnumerateFiles(Path.Combine(HeadlessApp.ProfileFolder, "logs"))
        .SelectMany(WindowDriver.ReadLogLines)
        .Count(line => line.Contains("cat-file", StringComparison.Ordinal));

    private sealed class FixedTheme : ISyntaxTheme
    {
        public SyntaxColor? ColorOf(IReadOnlyList<string> scopes) =>
            scopes.Count == 0 ? null : scopes[0] switch
            {
                "keyword" => Keyword,
                "comment" => Comment,
                _ => null,
            };
    }
}
