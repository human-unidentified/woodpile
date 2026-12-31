using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App;
using Woodpile.App.Controls;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Highlighting;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RepoBrowserContentsWindowTests(HeadlessApp app)
{
    [Theory]
    [InlineData('\u2028', "a\\u2028b")]
    [InlineData('\u2029', "a\\u2029b")]
    [InlineData('\u0085', "a\\u0085b")]
    [InlineData('\r', "a\\u000Db")]
    [InlineData('\v', "a\\u000Bb")]
    [InlineData('\f', "a\\u000Cb")]
    public async Task ContentsLayout_ShowsEmbeddedLineSeparatorsOnOneRow(char separator, string expected)
    {
        await app.RunAsync(driver =>
        {
            var text = $"a{separator}b";
            var typeface = new Typeface("Arial");
            var layout = new ContentsLineLayout(text, new ContentsTextMeasurer(typeface, 13));
            var display = layout.BuildChunkDisplay(0, out _, out _);
            Assert.Equal(expected, display);
            using var expectedLayout = new TextLayout(display, typeface, 13, Brushes.Black);
            Assert.Single(expectedLayout.TextLines);
            layout.GetRangePixels(1, 1, out var start, out var end);
            Assert.True(end > start);
            for (var index = 1; index < 7; index++)
            {
                var rect = expectedLayout.HitTestTextPosition(index);
                Assert.InRange(rect.X, start - 0.01, end + 0.01);
            }
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task ContentsWithSeparatorsAndBidi_SearchesAndCopiesOriginal()
    {
        using var repo = new TempRepo();
        const string line = "abc \u202eDEF\u202c\u2028z\u0085x\rY";
        repo.WriteFile("separators.txt", line + "\nnext\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            await ClickTreeRowAsync(driver, browser, model, "separators.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            Assert.Equal(line, model.ContentsLines![0]);
            Assert.Contains("\\u2028", control.LineDisplayForTests(1));
            Assert.Contains("\\u0085", control.LineDisplayForTests(1));
            Assert.Contains("\\u000D", control.LineDisplayForTests(1));
            model.ContentsFindText = "\u2028";
            model.FindInContents(true);
            Assert.Equal(1, model.CurrentContentsLine);
            control.Focus();
            WindowDriver.Press(browser, PhysicalKey.C, WindowDriver.PlatformModifier);
            var clipboard = TopLevel.GetTopLevel(browser)?.Clipboard
                ?? throw new InvalidOperationException("The headless app has no clipboard.");
            Assert.Equal(line, await clipboard.TryGetTextAsync());
        });
    }

    [Fact]
    public async Task WidthStatus_DoesNotMoveContentsWhenMeasurementFinishes()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            control.Lines = Enumerable.Range(0, 1000).Select(i => $"строка {i:D4}").ToArray();
            browser.UpdateLayout();
            Assert.True(control.IsMeasuringWidth);
            var before = control.TranslatePoint(new Point(0, 0), contents);
            await driver.WaitForAsync(() => !control.IsMeasuringWidth);
            browser.UpdateLayout();
            var after = control.TranslatePoint(new Point(0, 0), contents);
            Assert.True(before.HasValue && after.HasValue);
            Assert.Equal(before.Value.Y, after.Value.Y, 3);
        });
    }

    [Theory]
    [InlineData("measure")]
    [InlineData("render")]
    [InlineData("search")]
    public async Task LayoutFailure_StopsMeasurementAndRecoversForNewData(string stage)
    {
        await app.RunAsync(async driver =>
        {
            var control = new BlameViewControl { ShowAuthorColumn = false, DiffTypeface = new Typeface("Arial") };
            var window = new Window { Width = 600, Height = 400, Content = control };
            if (stage != "measure")
            {
                window.Show();
            }
            control.LayoutProbeForTests = (operation, text) =>
            {
                if (operation == stage && text == "BOOM")
                {
                    throw new InvalidOperationException("private file content must not be logged");
                }
            };
            control.Lines = ["BOOM"];
            window.UpdateLayout();
            if (stage == "render")
            {
                using var bitmap = new RenderTargetBitmap(new PixelSize(600, 400));
                bitmap.Render(control);
            }
            else if (stage == "search")
            {
                control.ScrollToMatch(1, 0, 1);
            }

            await driver.WaitForAsync(() => control.HasLayoutError && !control.IsMeasuringWidth);
            Assert.Contains("width is incomplete", control.LayoutErrorText);
            control.Lines = ["recovered"];
            await driver.WaitForAsync(() => !control.HasLayoutError && !control.IsMeasuringWidth);
            Assert.Equal(1, control.MeasuredLineCountForTests);
            if (window.IsVisible)
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task LayoutFailure_ShowsErrorAndStillCopiesTheOriginalLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "BOOM\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            var error = contents.FindControl<TextBlock>("WidthFailureStatus")!;
            control.LayoutProbeForTests = (_, text) =>
            {
                if (text == "BOOM")
                {
                    throw new InvalidOperationException("private file content must not be logged");
                }
            };
            control.DiffFontSize += 1;
            await driver.WaitForAsync(() => control.HasLayoutError && error.IsVisible && !control.IsMeasuringWidth);
            var logs = Directory.GetFiles(AppPaths.ForCurrentProcess().LogsDirectory, "*.log")
                .SelectMany(File.ReadLines)
                .Where(line => line.Contains("Contents text layout failed", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(logs);
            Assert.All(logs, line =>
            {
                Assert.Contains(nameof(InvalidOperationException), line);
                Assert.DoesNotContain("private file content", line);
            });
            browser.UpdateLayout();
            var point = control.TranslatePoint(new Point(4, MonoTextMetrics.RowHeight(control.DiffFontSize) / 2), browser);
            Assert.True(point.HasValue);
            browser.MouseDown(point.Value, MouseButton.Left);
            browser.MouseUp(point.Value, MouseButton.Left);
            Assert.Equal(1, model.CurrentContentsLine);
            WindowDriver.Press(browser, PhysicalKey.C, WindowDriver.PlatformModifier);
            var clipboard = TopLevel.GetTopLevel(browser)?.Clipboard
                ?? throw new InvalidOperationException("The headless app has no clipboard.");
            Assert.Equal("BOOM", await clipboard.TryGetTextAsync());
            WindowDriver.Press(browser, PhysicalKey.W, WindowDriver.PlatformModifier);
            await driver.ConfirmCloseAsync(browser);
            await driver.WaitForAsync(() => FindBrowserOrDefault() is null);
            Assert.False(control.IsMeasuringWidth);
        });
    }

    [Fact]
    public async Task LayoutFailure_QueuedReportDoesNotAffectReplacementOrClosedControl()
    {
        await app.RunAsync(async driver =>
        {
            var control = new BlameViewControl { ShowAuthorColumn = false, DiffTypeface = new Typeface("Arial") };
            control.LayoutProbeForTests = (stage, text) =>
            {
                if (stage == "search" && text == "BOOM")
                {
                    throw new InvalidOperationException("private file content must not be logged");
                }
            };
            control.Lines = ["BOOM"];
            control.ScrollToMatch(1, 0, 1);
            control.Lines = ["recovered"];
            await driver.WaitForAsync(() => !control.IsMeasuringWidth);
            Assert.False(control.HasLayoutError);
            Assert.Equal(1, control.MeasuredLineCountForTests);
            control.Lines = ["BOOM"];
            control.ScrollToMatch(1, 0, 1);
            control.Clear();
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.False(control.HasLayoutError);
            Assert.False(control.IsMeasuringWidth);
            Assert.Equal(0, control.CachedContentLinesForTests);
        });
    }

    [Fact]
    public async Task WidthMeasurement_ExpandsInBatchesAndFinishesWithExactWidestLine()
    {
        await app.RunAsync(async driver =>
        {
            string[] lines = ["i", "ii", "WWWWWWWWWWWWWWWWWWWW"];
            var typeface = new Typeface("Arial");
            var control = new BlameViewControl { ShowAuthorColumn = false, DiffTypeface = typeface, Lines = lines };
            Assert.True(control.IsMeasuringWidth);
            Assert.Equal(0, control.MeasuredLineCountForTests);
            control.MeasureBatchForTests(1);
            var first = control.MeasuredMaxWidthForTests;
            Assert.Equal(1, control.MeasuredLineCountForTests);
            control.MeasureBatchForTests(1);
            var second = control.MeasuredMaxWidthForTests;
            Assert.True(second > first);
            control.MeasureBatchForTests(1);
            using var expected = new TextLayout(lines[^1], typeface, control.DiffFontSize, Brushes.Black);
            Assert.InRange(control.MeasuredMaxWidthForTests,
                expected.WidthIncludingTrailingWhitespace - 0.01, expected.WidthIncludingTrailingWhitespace + 0.01);
            Assert.True(control.MeasuredMaxWidthForTests > second);
            Assert.Equal(3, control.MeasuredLineCountForTests);
            await driver.WaitForAsync(() => !control.IsMeasuringWidth);
        });
    }

    [Fact]
    public async Task WidthMeasurement_PrioritizesRequestedLineAndDiscardsOldGenerations()
    {
        await app.RunAsync(async driver =>
        {
            var lines = Enumerable.Range(0, 1000).Select(i => $"строка {i:D4}").ToArray();
            var control = new BlameViewControl { ShowAuthorColumn = false, DiffTypeface = new Typeface("Arial"), Lines = lines };
            Assert.True(control.IsMeasuringWidth);
            control.ScrollToMatch(1000, 3, 1);
            Assert.True(control.IsLineMeasuredForTests(1000));
            Assert.False(control.IsLineMeasuredForTests(999));
            Assert.True(control.CachedContentLinesForTests <= 512);

            control.Lines = ["new"];
            Assert.False(control.IsLineMeasuredForTests(1));
            Assert.Equal(0, control.MeasuredLineCountForTests);
            control.DiffFontSize = 20;
            Assert.True(control.IsMeasuringWidth);
            control.MeasureBatchForTests(1);
            var width = control.MeasuredMaxWidthForTests;
            await driver.WaitForAsync(() => !control.IsMeasuringWidth);
            Assert.Equal(1, control.MeasuredLineCountForTests);
            Assert.Equal(width, control.MeasuredMaxWidthForTests);
            control.Clear();
            Assert.False(control.IsMeasuringWidth);
            Assert.Equal(0, control.CachedContentLinesForTests);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.False(control.IsMeasuringWidth);
            Assert.Equal(0, control.MeasuredLineCountForTests);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WidthMeasurement_ManyDistinctLines_DoesNotBuildLayoutsUpFront(bool cyrillic)
    {
        await app.RunAsync(async driver =>
        {
            var lines = Enumerable.Range(0, 1200)
                .Select(i => cyrillic ? $"строка {i:D4} {new string('я', i % 25)}" : $"row {i:D4} {new string('W', i % 25)}")
                .ToArray();
            lines[^1] = (cyrillic ? "последняя " : "last ") + new string('W', 200);
            var typeface = new Typeface("Arial");
            var control = new BlameViewControl { ShowAuthorColumn = false, DiffTypeface = typeface, Lines = lines };
            Assert.Equal(0, control.MeasuredLineCountForTests);
            Assert.Equal(0, control.CachedContentLinesForTests);
            Assert.True(control.IsMeasuringWidth);
            control.ScrollToMatch(lines.Length, lines[^1].Length - 1, 1);
            Assert.True(control.IsLineMeasuredForTests(lines.Length));
            Assert.True(control.MeasuredLineCountForTests < lines.Length);
            await driver.WaitForAsync(() => !control.IsMeasuringWidth);
            using var expected = new TextLayout(lines[^1], typeface, control.DiffFontSize, Brushes.Black);
            Assert.InRange(control.MeasuredMaxWidthForTests,
                expected.WidthIncludingTrailingWhitespace - 0.01, expected.WidthIncludingTrailingWhitespace + 0.01);
            Assert.Equal(lines.Length, control.MeasuredLineCountForTests);
            Assert.True(control.CachedContentLinesForTests <= 512);
        });
    }

    [Fact]
    public async Task WidthMeasurement_RendersVisibleLinesBeforeBackgroundScan()
    {
        await app.RunAsync(driver =>
        {
            var control = new BlameViewControl { ShowAuthorColumn = false, DiffTypeface = new Typeface("Arial") };
            var window = new Window { Width = 600, Height = 400, Content = control };
            window.Show();
            control.Lines = Enumerable.Range(0, 1000).Select(i => $"строка {i:D4}").ToArray();
            window.UpdateLayout();
            using var bitmap = new RenderTargetBitmap(new PixelSize(600, 400));
            bitmap.Render(control);
            Assert.True(control.IsLineMeasuredForTests(1));
            Assert.False(control.IsLineMeasuredForTests(1000));
            Assert.True(control.MeasuredLineCountForTests < 1000);
            window.Close();
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task WidthMeasurement_ShowsStatusAndScrollsToUnmeasuredLastLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            var status = contents.FindControl<TextBlock>("WidthMeasurementStatus")!;
            control.DiffTypeface = new Typeface("Arial");
            var lines = Enumerable.Range(0, 1000).Select(i => $"строка {i:D4}").ToArray();
            lines[^1] = new string('W', 500) + "needle";
            control.Lines = lines;
            Assert.True(control.IsMeasuringWidth);
            Assert.True(status.IsVisible);
            Assert.False(control.IsLineMeasuredForTests(1000));
            control.ScrollToMatch(1000, 500, 6);
            Assert.True(control.IsLineMeasuredForTests(1000));
            await driver.WaitForAsync(() => control.IsCharacterVisible(1000, 500));
            Assert.True(control.HorizontalOffset > 0);
            await driver.WaitForAsync(() => !control.IsMeasuringWidth);
            await driver.WaitForAsync(() => !status.IsVisible);
            Assert.Equal(lines.Length, control.MeasuredLineCountForTests);
            var columns = BlameColumns.Create(control.CharWidth, control.GutterWidth, showAuthorColumn: false);
            var expectedExtent = columns.TextLeft + control.LineTextWidthForTests(lines.Length)
                + UiTokens.Thickness("WpScrollBarGutter").Right;
            await driver.WaitForAsync(() => Math.Abs(control.HorizontalExtent - expectedExtent) < 1);
            Assert.True(control.CachedContentLinesForTests <= 512);
        });
    }

    [Theory]
    [InlineData("abc \u202eDEF\u202c xyz", 'E')]
    [InlineData("abc \u2067אבג\u2069 xyz", 'ב')]
    public async Task ContentsLayout_PreservesBidiControlsAndMatchesTextLayout(string text, char needle)
    {
        await app.RunAsync(driver =>
        {
            var typeface = new Typeface("Arial");
            var contents = new ContentsLineLayout(text, new ContentsTextMeasurer(typeface, 13));
            var display = contents.BuildChunkDisplay(0, out _, out _);
            Assert.Equal(text, display);
            using var expected = new TextLayout(text, typeface, 13, Brushes.Black);
            Assert.InRange(contents.Width, expected.WidthIncludingTrailingWhitespace - 0.01,
                expected.WidthIncludingTrailingWhitespace + 0.01);
            var index = text.IndexOf(needle);
            contents.GetRangePixels(index, 1, out var start, out var end);
            var position = expected.HitTestTextPosition(index);
            Assert.InRange(position.X, start - 0.01, end + 0.01);
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData(520)]
    [InlineData(4086)]
    public async Task ContentsLayout_BidiAcrossChunks_MatchesWholeText(int count)
    {
        await app.RunAsync(driver =>
        {
            var text = "abc \u202e" + new string('A', count) + "\u202c end";
            var typeface = new Typeface("Arial");
            var contents = new ContentsLineLayout(text, new ContentsTextMeasurer(typeface, 13));
            using var expected = new TextLayout(text, typeface, 13, Brushes.Black);
            var index = 10;
            contents.GetRangePixels(index, 1, out var start, out var end);
            var rect = expected.HitTestTextPosition(index);
            Assert.InRange(rect.X, start - 0.01, end + 0.01);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task OversizedComplexLine_ShowsNoticeWithoutChangingCopiedContent()
    {
        using var repo = new TempRepo();
        var line = "\u202e" + new string('A', ContentsLineLayout.MaxLineChars - 1) + "\u202c";
        repo.WriteFile("long-bidi.txt", line);
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            await ClickTreeRowAsync(driver, browser, model, "long-bidi.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            Assert.Equal($"Line too long to display accurately. Select the line and press {Shortcuts.Modifier}+C to copy it.", control.LineDisplayForTests(1));
            Assert.Equal(0, model.CurrentContentsLine);
            browser.UpdateLayout();
            var point = control.TranslatePoint(new Point(4, MonoTextMetrics.RowHeight(control.DiffFontSize) / 2), browser);
            Assert.True(point.HasValue);
            browser.MouseDown(point.Value, MouseButton.Left);
            browser.MouseUp(point.Value, MouseButton.Left);
            Assert.Equal(1, model.CurrentContentsLine);
            WindowDriver.Press(browser, PhysicalKey.C, WindowDriver.PlatformModifier);
            var clipboard = TopLevel.GetTopLevel(browser)?.Clipboard
                ?? throw new InvalidOperationException("The headless app has no clipboard.");
            Assert.Equal(line, await clipboard.TryGetTextAsync());
        });
    }

    [Fact]
    public async Task FindInOversizedComplexLine_SelectsLineWithoutScrollingPlaceholderRight()
    {
        using var repo = new TempRepo();
        var lines = Enumerable.Range(1, 45).Select(number => $"line {number}").ToList();
        lines.Add("\u202e" + new string('A', ContentsLineLayout.MaxLineChars) + "RIGHT_NEEDLE" +
                  new string('B', 80) + "\u202c");
        repo.WriteFile("long-bidi.txt", string.Join('\n', lines) + "\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            var findBox = contents.FindControl<TextBox>("FindBox")!;
            browser.Width = browser.MinWidth;
            await ClickTreeRowAsync(driver, browser, model, "long-bidi.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            browser.UpdateLayout();
            await driver.WaitForAsync(() => control.HorizontalExtent > control.HorizontalViewport + 1);
            Assert.Contains("Line too long to display accurately", control.LineDisplayForTests(46));

            WindowDriver.Press(browser, PhysicalKey.F, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.IsContentsFindVisible && findBox.IsFocused);
            findBox.Text = "RIGHT_NEEDLE";
            await driver.WaitForAsync(() => model.ContentsFindText == "RIGHT_NEEDLE");
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.CurrentContentsLine == 46 && model.ContentsFindStatus == "1 of 1");
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            browser.UpdateLayout();

            Assert.Equal(46, model.CurrentContentsLine);
            Assert.Contains("Line too long to display accurately", control.LineDisplayForTests(46));
            Assert.Equal(0, control.HorizontalOffset);
            Assert.True(control.IsCharacterVisible(46, 0));
            Assert.True(control.ScrollViewerForTests.Offset.Y > 0);
        });
    }

    [Fact]
    public async Task BlameControl_ReattachingPreservesDisplayedLines()
    {
        await app.RunAsync(driver =>
        {
            var control = new BlameViewControl { ShowAuthorColumn = false, Lines = ["abc"] };
            var panel = new StackPanel();
            var window = new Window { Content = panel };
            panel.Children.Add(control);
            window.Show();
            window.UpdateLayout();
            Assert.True(control.LineTextWidthForTests(1) > 0);
            control.CurrentLine = 1;
            Func<BlameCommit, string?> provider = _ => "message";
            control.MessageProvider = provider;
            panel.Children.Remove(control);
            panel.Children.Add(control);
            window.UpdateLayout();
            Assert.True(control.LineTextWidthForTests(1) > 0);
            Assert.Equal(1, control.CurrentLine);
            Assert.Same(provider, control.MessageProvider);
            window.Close();
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task FolderContents_OpenWithEnterAndDoubleClick_AndHideBlame()
    {
        using var repo = TreeListRepo.Create(TreeKind.BrowseFiles);
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var contentsControl = contents.FindControl<BlameViewControl>("ContentsControl")!;
            Assert.False(contentsControl.ShowAuthorColumn);
            await driver.WaitForAsync(() => model.IsContentsFolder && !model.IsContentsLoading && model.HasContentsEntries);
            Assert.Equal(["a", "main"], model.ContentsEntries.Select(entry => entry.Name));

            var blameToggle = browser.GetVisualDescendants().OfType<ToggleButton>()
                .Single(button => Equals(button.Content, "Blame"));
            await ClickTreeRowAsync(driver, browser, model, "a");
            await driver.WaitForAsync(() => model.SelectedRow?.Path == "a" && !model.IsContentsLoading &&
                                          model.ContentsEntries.Count == 3);
            Assert.False(blameToggle.IsEnabled);
            Assert.False(model.CanBlame);
            Assert.Null(model.Blame);
            var folderList = contents.FindControl<ListBox>("FolderList")!;
            Assert.True(folderList.IsEffectivelyVisible);
            Assert.Equal(["deep", "one", "two"], model.ContentsEntries.Select(entry => entry.Name));

            var one = model.ContentsEntries.Single(entry => entry.Name == "one");
            folderList.SelectedItem = one;
            folderList.ScrollIntoView(one);
            folderList.UpdateLayout();
            var oneItem = Assert.IsType<ListBoxItem>(folderList.ContainerFromItem(one));
            Assert.True(oneItem.Focus());
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.SelectedRow?.Path == "a/one" && !model.IsContentsLoading &&
                                          model.HasContentsLines);
            Assert.Equal(["first"], model.ContentsLines);
            Assert.Equal(["first"], contentsControl.Lines);
            Assert.True(contentsControl.IsEffectivelyVisible);
            Assert.True(blameToggle.IsEnabled);
            await driver.WaitForAsync(() => contentsControl.IsFocused);

            await ClickTreeRowAsync(driver, browser, model, "a");
            await driver.WaitForAsync(() => model.SelectedRow?.Path == "a" && !model.IsContentsLoading &&
                                          model.ContentsEntries.Count == 3);
            folderList = contents.FindControl<ListBox>("FolderList")!;
            var deep = model.ContentsEntries.Single(entry => entry.Name == "deep");
            folderList.ScrollIntoView(deep);
            folderList.UpdateLayout();
            var deepItem = Assert.IsType<ListBoxItem>(folderList.ContainerFromItem(deep));
            WindowDriver.Click(deepItem, MouseButton.Left, times: 2);
            await driver.WaitForAsync(() => model.SelectedRow?.Path == "a/deep" && !model.IsContentsLoading &&
                                          model.HasContentsEntries);
            Assert.Equal("x", Assert.Single(model.ContentsEntries).Name);
            Assert.False(blameToggle.IsEnabled);
            Assert.Equal(BrowserDetailMode.Contents, model.DetailMode);
            await driver.WaitForAsync(() => folderList.IsKeyboardFocusWithin,
                () => $"focused: {browser.FocusManager?.GetFocusedElement()?.GetType().Name}");
        });
    }

    [Fact]
    public async Task ContentsControl_WithoutAuthors_SelectsLinesWithoutBlameActivation()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\ntwo\nthree\nfour\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            Assert.False(control.ShowAuthorColumn);
            Assert.Null(control.Model);
            browser.UpdateLayout();
            var rowHeight = MonoTextMetrics.RowHeight(control.DiffFontSize);
            var point = control.TranslatePoint(new Point(4, (2 * rowHeight) + (rowHeight / 2)), browser);
            Assert.True(point.HasValue);
            browser.MouseMove(point.Value);
            browser.MouseDown(point.Value, MouseButton.Left);
            browser.MouseUp(point.Value, MouseButton.Left);
            await driver.WaitForAsync(() => model.CurrentContentsLine == 3);
            Assert.True(control.IsFocused);

            browser.MouseDown(point.Value, MouseButton.Left);
            browser.MouseUp(point.Value, MouseButton.Left);
            WindowDriver.Press(browser, PhysicalKey.Enter);
            Assert.Equal(BrowserDetailMode.Contents, model.DetailMode);
            Assert.Null(model.Blame);
            Assert.Equal(3, model.CurrentContentsLine);
            Assert.Equal("three", model.CurrentContentsLineText);
        });
    }

    [Fact]
    public async Task FileContents_SearchShortcutsCopyAndBlameRoundTrip()
    {
        using var repo = new TempRepo();
        repo.WriteFile("notes.txt", "alpha\nneedle one\nbeta\nneedle two\n");
        repo.WriteFile("dir/file.txt", "content\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var contentsControl = contents.FindControl<BlameViewControl>("ContentsControl")!;
            var findBox = contents.FindControl<TextBox>("FindBox")!;
            var blameHost = browser.FindControl<BlameView>("BlameHost")!;
            var blameControl = blameHost.FindControl<BlameViewControl>("BlameControl")!;
            await ClickTreeRowAsync(driver, browser, model, "notes.txt");
            await driver.WaitForAsync(() => model.SelectedRow?.Path == "notes.txt" && !model.IsContentsLoading &&
                                          model.HasContentsLines);
            Assert.Equal(["alpha", "needle one", "beta", "needle two"], model.ContentsLines);
            Assert.Equal(model.ContentsLines, contentsControl.Lines);
            Assert.False(contentsControl.ShowAuthorColumn);

            WindowDriver.Press(browser, PhysicalKey.F, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.IsContentsFindVisible && findBox.IsFocused);
            findBox.Text = "needle";
            await driver.WaitForAsync(() => model.ContentsFindText == "needle");
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.CurrentContentsLine == 2 && model.ContentsFindStatus == "1 of 2");
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.CurrentContentsLine == 4 && model.ContentsFindStatus == "2 of 2");
            WindowDriver.Press(browser, PhysicalKey.Enter, RawInputModifiers.Shift);
            await driver.WaitForAsync(() => model.CurrentContentsLine == 2 && model.ContentsFindStatus == "1 of 2");
            WindowDriver.Press(browser, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !model.IsContentsFindVisible && contentsControl.IsFocused);
            WindowDriver.Press(browser, PhysicalKey.F3);
            await driver.WaitForAsync(() => model.CurrentContentsLine == 4 && model.ContentsFindStatus == "2 of 2");

            WindowDriver.Press(browser, PhysicalKey.C, WindowDriver.PlatformModifier);
            var clipboard = TopLevel.GetTopLevel(browser)?.Clipboard
                ?? throw new InvalidOperationException("The headless app has no clipboard.");
            var copied = await clipboard.TryGetTextAsync();
            Assert.Equal("needle two", copied);
            Assert.Equal(ScrollBarVisibility.Auto, contentsControl.ScrollViewerForTests.HorizontalScrollBarVisibility);
            Assert.Equal("Contents", AutomationProperties.GetName(contents));
            Assert.Equal("File contents", AutomationProperties.GetName(contentsControl));

            BlameState? focusedAtState = null;
            blameControl.GotFocus += (_, _) => focusedAtState = model.Blame?.State;
            var treeList = browser.FindControl<ListBox>("TreeList")!;
            var selectedRow = Assert.IsType<RepoTreeRow>(model.SelectedRow);
            treeList.ScrollIntoView(selectedRow);
            treeList.UpdateLayout();
            var selectedTreeItem = Assert.IsType<ListBoxItem>(treeList.ContainerFromItem(selectedRow));
            Assert.True(selectedTreeItem.Focus());
            Assert.True(treeList.IsKeyboardFocusWithin);
            WindowDriver.Press(browser, PhysicalKey.Digit3, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Blame && blameHost.ViewModel is not null);
            var blame = Assert.IsType<BlameViewModel>(blameHost.ViewModel);
            await driver.WaitForAsync(() => blame.State == BlameState.Ready && blameControl.IsFocused);
            Assert.Equal(BlameState.Ready, focusedAtState);
            Assert.True(blameHost.IsEffectivelyVisible);
            Assert.True(blameControl.ShowAuthorColumn);
            Assert.Equal(ScrollBarVisibility.Auto, blameControl.ScrollViewerForTests.HorizontalScrollBarVisibility);
            Assert.Equal(4, blame.Lines?.Count);
            Assert.True(blame.ShowCommitEnabled);
            Assert.Same(blame, model.Blame);
            Assert.False(model.IsContentsMode);

            var contentsFocusedWhenReady = false;
            contentsControl.GotFocus += (_, _) =>
                contentsFocusedWhenReady = !model.IsContentsLoading && model.HasContentsLines;
            WindowDriver.Press(browser, PhysicalKey.Digit1, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Contents && blameHost.ViewModel is null);
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines && contentsControl.IsFocused);
            Assert.True(contentsFocusedWhenReady);
            Assert.Null(model.Blame);
            Assert.Equal(BlameState.Idle, blame.State);
            Assert.Null(blame.Lines);
            Assert.Equal(["alpha", "needle one", "beta", "needle two"], model.ContentsLines);
            Assert.False(model.IsContentsFindVisible);
            Assert.Equal(string.Empty, model.ContentsFindText);

            WindowDriver.Press(browser, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.History);
            Assert.False(contents.IsVisible);
            Assert.False(blameHost.IsVisible);
            WindowDriver.Press(browser, PhysicalKey.Digit1, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Contents && !model.IsContentsLoading && model.HasContentsLines);
        });
    }

    [Fact]
    public async Task EscInBlame_ClosesFindFirst_ThenReturnsToContentsWithFocus()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "alpha\nbeta\ngamma\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var contentsControl = contents.FindControl<BlameViewControl>("ContentsControl")!;
            var contentsFind = contents.FindControl<TextBox>("FindBox")!;
            var blameHost = browser.FindControl<BlameView>("BlameHost")!;
            var blameControl = blameHost.FindControl<BlameViewControl>("BlameControl")!;
            var blameFind = blameHost.FindControl<TextBox>("FindBox")!;
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            WindowDriver.Press(browser, PhysicalKey.Digit3, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Blame && model.Blame is { State: BlameState.Ready } &&
                                          blameControl.IsFocused);
            var blame = model.Blame!;

            WindowDriver.Press(browser, PhysicalKey.F, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => blame.IsFindVisible && blameFind.IsFocused);
            WindowDriver.Press(browser, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !blame.IsFindVisible && blameControl.IsFocused);
            Assert.Equal(BrowserDetailMode.Blame, model.DetailMode);
            Assert.Same(blame, model.Blame);

            WindowDriver.Press(browser, PhysicalKey.F, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => blame.IsFindVisible && blameFind.IsFocused);
            Assert.True(blameControl.Focus());
            WindowDriver.Press(browser, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !blame.IsFindVisible && blameControl.IsFocused);
            Assert.Equal(BrowserDetailMode.Blame, model.DetailMode);
            Assert.Same(blame, model.Blame);
            Assert.NotNull(FindBrowserOrDefault());

            WindowDriver.Press(browser, PhysicalKey.Escape);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Contents && model.Blame is null);
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines && contentsControl.IsFocused);
            Assert.NotNull(FindBrowserOrDefault());

            WindowDriver.Press(browser, PhysicalKey.F, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.IsContentsFindVisible && contentsFind.IsFocused);
            WindowDriver.Press(browser, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !model.IsContentsFindVisible && contentsControl.IsFocused);
            Assert.Equal(BrowserDetailMode.Contents, model.DetailMode);
        });
    }

    [Fact]
    public async Task LongContentsLine_ScrollsHorizontally_AndFindRevealsMatchAtRight()
    {
        using var repo = new TempRepo();
        var line = "START " + new string('x', 600) + "RIGHT_NEEDLE" + new string('y', 600) + "TAIL";
        repo.WriteFile("long.txt", line);
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            var findBox = contents.FindControl<TextBox>("FindBox")!;
            await ClickTreeRowAsync(driver, browser, model, "long.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            browser.UpdateLayout();
            await driver.WaitForAsync(() => control.HorizontalExtent > control.HorizontalViewport + 1);
            Assert.Equal(ScrollBarVisibility.Auto, control.ScrollViewerForTests.HorizontalScrollBarVisibility);

            var needleIndex = line.IndexOf("RIGHT_NEEDLE", StringComparison.Ordinal);
            var tailIndex = line.IndexOf("TAIL", StringComparison.Ordinal);
            Assert.False(control.IsCharacterVisible(1, needleIndex));
            Assert.False(control.IsCharacterVisible(1, tailIndex));

            WindowDriver.Press(browser, PhysicalKey.F, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.IsContentsFindVisible && findBox.IsFocused);
            findBox.Text = "RIGHT_NEEDLE";
            await driver.WaitForAsync(() => model.ContentsFindText == "RIGHT_NEEDLE");
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.CurrentContentsLine == 1 && model.ContentsFindStatus == "1 of 1");
            await driver.WaitForAsync(() => control.HorizontalOffset > 0 && control.IsCharacterVisible(1, needleIndex));
            Assert.True(control.HorizontalOffset > 0);

            var scroll = control.ScrollViewerForTests;
            scroll.Offset = new Vector(Math.Max(0, scroll.Extent.Width - scroll.Viewport.Width), scroll.Offset.Y);
            await driver.WaitForAsync(() => control.IsCharacterVisible(1, tailIndex) &&
                                          control.IsCharacterVisible(1, line.Length - 1));
            Assert.True(control.IsCharacterVisible(1, line.Length - 1));
        });
    }

    [Fact]
    public async Task LargeLineNumbers_WidenTheGutter()
    {
        using var repo = new TempRepo();
        var content = string.Concat(Enumerable.Range(1, 10000).Select(number => $"line {number}\n"));
        repo.WriteFile("many.txt", content);
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            await ClickTreeRowAsync(driver, browser, model, "many.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.ContentsLines is { Count: 10000 });
            browser.UpdateLayout();
            var expected = MonoTextMetrics.LineNumberGutterWidth(control.DiffFontSize, control.CharWidth, 10000);
            Assert.True(control.GutterWidth >= expected);
            Assert.True(control.GutterWidth > MonoTextMetrics.GutterWidth(control.DiffFontSize));
        });
    }

    [Fact]
    public async Task TwoMiBOneLineFile_OpensScrollsToTheTail_AndDoesNotHang()
    {
        using var repo = new TempRepo();
        const int size = 2 * 1024 * 1024;
        var line = new string('x', size - 4) + "TAIL";
        repo.WriteFile("huge.txt", line);
        repo.Commit("Huge");
        repo.WriteFile("small.txt", "small\n");
        repo.Commit("Small");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 2);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            await ClickTreeRowAsync(driver, browser, model, "huge.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            browser.UpdateLayout();
            await driver.WaitForAsync(() => control.HorizontalExtent > control.HorizontalViewport + 1);
            Assert.Single(model.ContentsLines!);
            Assert.Equal(size, model.ContentsLines![0].Length);
            Assert.False(control.IsCharacterVisible(1, size - 1));
            var scroll = control.ScrollViewerForTests;
            scroll.Offset = new Vector(Math.Max(0, scroll.Extent.Width - scroll.Viewport.Width), scroll.Offset.Y);
            await driver.WaitForAsync(() => control.IsCharacterVisible(1, size - 1));
            Assert.True(control.IsCharacterVisible(1, size - 1));
        });
    }

    [Fact]
    public async Task LongNonuniformTwoMiBLine_ScrollsToTheTailWithoutPerFrameRescan()
    {
        using var repo = new TempRepo();
        const int size = 2 * 1024 * 1024;
        var line = "\t" + new string('x', size - 5) + "TAIL";
        repo.WriteFile("tabs.txt", line);
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            await ClickTreeRowAsync(driver, browser, model, "tabs.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            browser.UpdateLayout();
            await driver.WaitForAsync(() => control.HorizontalExtent > control.HorizontalViewport + 1);
            Assert.Equal(size, model.ContentsLines![0].Length);
            Assert.Equal("TAIL", model.ContentsLines[0][^4..]);
            Assert.False(control.LineUsesPixelLayoutForTests(1));
            Assert.False(control.IsCharacterVisible(1, size - 1));
            var scroll = control.ScrollViewerForTests;
            scroll.Offset = new Vector(Math.Max(0, scroll.Extent.Width - scroll.Viewport.Width), scroll.Offset.Y);
            await driver.WaitForAsync(() => control.IsCharacterVisible(1, size - 1));
            Assert.True(control.IsCharacterVisible(1, size - 1));
        });
    }

    [Fact]
    public async Task ProportionalFont_UsesMeasuredWidth_AndRevealsFarRightTail()
    {
        using var repo = new TempRepo();
        var line = string.Concat(Enumerable.Repeat("AVATAR To 12345 ", 18)) + "RIGHT_NEEDLE" + "TAIL";
        repo.WriteFile("proportional.txt", line);
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var family = FindProportionalFontFamily();
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            model.Diff.Font = new FontSelection(family, 13, TextWeight.Normal);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            var findBox = contents.FindControl<TextBox>("FindBox")!;
            await ClickTreeRowAsync(driver, browser, model, "proportional.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            await driver.WaitForAsync(() => control.LineUsesPixelLayoutForTests(1) && control.DiffTypeface is not null);
            browser.UpdateLayout();

            var typeface = control.DiffTypeface ?? new Typeface(family);
            var expected = new FormattedText(
                line,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                typeface,
                control.DiffFontSize,
                Brushes.Black).WidthIncludingTrailingWhitespace;
            Assert.InRange(control.LineTextWidthForTests(1), expected - 0.5, expected + 0.5);
            await driver.WaitForAsync(() => control.HorizontalExtent > control.HorizontalViewport + 1);

            var needle = line.IndexOf("RIGHT_NEEDLE", StringComparison.Ordinal);
            var tail = line.Length - 1;
            Assert.False(control.IsCharacterVisible(1, needle));
            Assert.False(control.IsCharacterVisible(1, tail));

            WindowDriver.Press(browser, PhysicalKey.F, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.IsContentsFindVisible && findBox.IsFocused);
            findBox.Text = "RIGHT_NEEDLE";
            await driver.WaitForAsync(() => model.ContentsFindText == "RIGHT_NEEDLE");
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.CurrentContentsLine == 1 && model.ContentsFindStatus == "1 of 1");
            await driver.WaitForAsync(() => control.HorizontalOffset > 0 &&
                                          control.IsCharacterVisible(1, needle) &&
                                          control.IsCharacterVisible(1, needle + 11));
            control.ScrollToMatch(1, tail, 1);
            await driver.WaitForAsync(() => control.IsCharacterVisible(1, tail));
            Assert.True(control.IsCharacterVisible(1, tail));
        });
    }

    [Fact]
    public async Task UnicodeGraphemeClusters_RevealAsWholeClusters_InDefaultAndProportionalFonts()
    {
        using var repo = new TempRepo();
        var clusters = new[]
        {
            "e\u0301", "❤\uFE0F", "👍🏽", "👨‍👩‍👧‍👦", "𠀀", "中", "1\uFE0F\u20E3", "🇺🇸", "a\uFE0E"
        };
        var prefix = string.Concat(Enumerable.Repeat("ab ", 170)) + "\t";
        var middle = string.Join("|", clusters);
        var line = prefix + middle + "|RIGHT_NEEDLE|TAIL";
        repo.WriteFile("unicode.txt", line + "\n" + middle);
        repo.Commit("First");
        var positions = new List<(int Index, int Length)>();
        var at = prefix.Length;
        foreach (var cluster in clusters)
        {
            positions.Add((at, cluster.Length));
            at += cluster.Length;
            at++;
        }

        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            var findBox = contents.FindControl<TextBox>("FindBox")!;
            await ClickTreeRowAsync(driver, browser, model, "unicode.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.ContentsLines is { Count: 2 });
            browser.UpdateLayout();
            Assert.True(control.LineUsesPixelLayoutForTests(1));
            Assert.Equal(1, control.LineChunkCountForTests(1));
            Assert.Equal(1, control.LineChunkCountForTests(2));
            await driver.WaitForAsync(() => control.HorizontalExtent > control.HorizontalViewport + 1);

            var defaultTypeface = control.DiffTypeface ?? throw new InvalidOperationException("The contents have no typeface.");
            var shortExpected = new FormattedText(
                middle,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                defaultTypeface,
                control.DiffFontSize,
                Brushes.Black).WidthIncludingTrailingWhitespace;
            Assert.InRange(control.LineTextWidthForTests(2), shortExpected - 0.5, shortExpected + 0.5);

            var needle = line.IndexOf("RIGHT_NEEDLE", StringComparison.Ordinal);
            Assert.False(control.IsCharacterVisible(1, needle));
            WindowDriver.Press(browser, PhysicalKey.F, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.IsContentsFindVisible && findBox.IsFocused);
            findBox.Text = "RIGHT_NEEDLE";
            await driver.WaitForAsync(() => model.ContentsFindText == "RIGHT_NEEDLE");
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.CurrentContentsLine == 1 && model.ContentsFindStatus == "1 of 1");
            await driver.WaitForAsync(() => control.HorizontalOffset > 0 && control.IsCharacterVisible(1, needle));

            await RevealAllClustersAsync(driver, control, positions);

            var defaultWidth = control.LineTextWidthForTests(1);
            var family = FindProportionalFontFamily();
            model.Diff.Font = new FontSelection(family, 13, TextWeight.Normal);
            await driver.WaitForAsync(() => control.LineUsesPixelLayoutForTests(1) &&
                                          Math.Abs(control.LineTextWidthForTests(1) - defaultWidth) > 1);
            await RevealAllClustersAsync(driver, control, positions);
            control.ScrollToMatch(1, line.Length - 1, 1);
            await driver.WaitForAsync(() => control.IsCharacterVisible(1, line.Length - 1));
            Assert.True(control.IsCharacterVisible(1, line.Length - 1));
        });
    }

    [Fact]
    public async Task PixelLineWithTab_MeasuresExpandedLine_AndRevealsUnicodeTail()
    {
        using var repo = new TempRepo();
        var line = "a\tb👍🏽e\u0301TAIL";
        var display = "a   b👍🏽e\u0301TAIL";
        repo.WriteFile("tabs.txt", line);
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            await ClickTreeRowAsync(driver, browser, model, "tabs.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            browser.UpdateLayout();
            Assert.True(control.LineUsesPixelLayoutForTests(1));
            var typeface = control.DiffTypeface ?? throw new InvalidOperationException("The contents have no typeface.");
            var expected = new FormattedText(
                display,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                typeface,
                control.DiffFontSize,
                Brushes.Black).WidthIncludingTrailingWhitespace;
            Assert.InRange(control.LineTextWidthForTests(1), expected - 0.5, expected + 0.5);

            control.ScrollToMatch(1, line.IndexOf("👍🏽", StringComparison.Ordinal), "👍🏽".Length);
            await driver.WaitForAsync(() => control.IsCharacterVisible(1, line.IndexOf("👍🏽", StringComparison.Ordinal)));
            var tail = line.Length - 1;
            control.ScrollToMatch(1, tail, 1);
            await driver.WaitForAsync(() => control.IsCharacterVisible(1, tail));
            Assert.True(control.IsCharacterVisible(1, tail));
        });
    }

    [Fact]
    public async Task PixelSearchMatchAcrossChunkBoundary_RevealsWholeToken()
    {
        using var repo = new TempRepo();
        var prefix = string.Concat(Enumerable.Repeat("é1", 252)) + "x";
        Assert.Equal(505, prefix.Length);
        var line = prefix + "RIGHT_NEEDLE" + new string('b', 600);
        repo.WriteFile("boundary.txt", line);
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            var findBox = contents.FindControl<TextBox>("FindBox")!;
            await ClickTreeRowAsync(driver, browser, model, "boundary.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            browser.UpdateLayout();
            Assert.True(control.LineUsesPixelLayoutForTests(1));
            Assert.Equal(1, control.LineChunkCountForTests(1));
            await driver.WaitForAsync(() => control.HorizontalExtent > control.HorizontalViewport + 1);

            var start = prefix.Length;
            var end = start + "RIGHT_NEEDLE".Length - 1;
            WindowDriver.Press(browser, PhysicalKey.F, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.IsContentsFindVisible && findBox.IsFocused);
            findBox.Text = "RIGHT_NEEDLE";
            await driver.WaitForAsync(() => model.ContentsFindText == "RIGHT_NEEDLE");
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.CurrentContentsLine == 1 && model.ContentsFindStatus == "1 of 1");
            await driver.WaitForAsync(() => control.IsCharacterVisible(1, start) && control.IsCharacterVisible(1, end));
            Assert.True(control.HorizontalOffset > 0);
        });
    }

    [Fact]
    public async Task PixelCaches_ClearOnDataChangeAndClose()
    {
        using var repo = new TempRepo();
        repo.WriteFile("unicode.txt", "e\u0301 ❤\uFE0F 👍🏽 中\n");
        repo.WriteFile("ascii.txt", "plain ascii\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var family = FindProportionalFontFamily();
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            model.Diff.Font = new FontSelection(family, 13, TextWeight.Normal);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            await ClickTreeRowAsync(driver, browser, model, "unicode.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines &&
                                          control.CachedMeasurerRunsForTests > 0);
            browser.UpdateLayout();
            await driver.WaitForAsync(() => control.CachedChunkLayoutsForTests > 0);

            await ClickTreeRowAsync(driver, browser, model, "ascii.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines &&
                                          model.SelectedRow?.Path == "ascii.txt");
            await driver.WaitForAsync(() => control.CachedMeasurerRunsForTests == 0);

            await ClickTreeRowAsync(driver, browser, model, "unicode.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines &&
                                          control.CachedMeasurerRunsForTests > 0);
            browser.UpdateLayout();

            WindowDriver.Press(browser, PhysicalKey.W, WindowDriver.PlatformModifier);
            await driver.ConfirmCloseAsync(browser);
            await driver.WaitForAsync(() => FindBrowserOrDefault() is null);
            Assert.Equal(0, control.CachedChunkLayoutsForTests);
            Assert.Equal(0, control.CachedContentSlicesForTests);
            Assert.Equal(0, control.CachedMeasurerRunsForTests);
        });
    }

    [Fact]
    public async Task DeferredFindScroll_IsDroppedAfterFileSwitchAndModeChange()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\ntwo\nthree\nmatch\ntail\n");
        repo.WriteFile("b.txt", "b1\nb2\nb3\nb4\nb5\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var aOid = repo.Run("rev-parse", "HEAD:a.txt").StandardOutput.Trim();
            var bOid = repo.Run("rev-parse", "HEAD:b.txt").StandardOutput.Trim();
            var contentsByOid = new Dictionary<string, string>
            {
                [aOid] = "one\ntwo\nthree\nmatch\ntail\n",
                [bOid] = "b1\nb2\nb3\nb4\nb5\n",
            };
            var browser = await OpenControlledBrowserAsync(driver, repo, (oid, size, maxBytes, token) =>
                Task.FromResult(new BlobContent(BlobContentKind.Text, contentsByOid[oid], size)));
            try
            {
                var model = browser.Model;
                var contents = browser.Window.FindControl<RepoContentsView>("ContentsView")!;
                var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
                var rowA = model.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "a.txt");
                var rowB = model.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "b.txt");

                model.SelectedRow = rowA;
                await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines &&
                                              model.SelectedRow == rowA);
                model.ContentsFindText = "match";
                model.FindInContents(forward: true);
                Assert.Equal(4, model.CurrentContentsLine);

                // The read of b.txt returns synchronously, so it replaces the contents before the posted callback.
                model.SelectedRow = rowB;
                Assert.Equal(0, model.CurrentContentsLine);
                Assert.Equal("b1", model.ContentsLines![0]);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                Assert.Equal(0, model.CurrentContentsLine);
                Assert.Equal(0, control.CurrentLine);
                Assert.Null(model.CurrentContentsLineText);

                // A search in the new file still scrolls to its match.
                model.ContentsFindText = "b4";
                model.FindInContents(forward: true);
                await driver.WaitForAsync(() => model.CurrentContentsLine == 4 && control.CurrentLine == 4);
                Assert.Equal("b4", model.CurrentContentsLineText);

                // A mode change before the posted callback drops the request too.
                model.FindInContents(forward: true);
                model.DetailMode = BrowserDetailMode.History;
                Assert.Equal(0, model.CurrentContentsLine);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                Assert.Equal(0, model.CurrentContentsLine);
                Assert.Equal(0, control.CurrentLine);
            }
            finally
            {
                await browser.CloseAsync(driver);
            }
        });
    }

    [Fact]
    public async Task TreeEnterOnFile_FromHistoryAndBlame_ReturnsToContentsWithFocus()
    {
        using var repo = new TempRepo();
        repo.WriteFile("notes.txt", "one\ntwo\nthree\nfour\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            var tree = browser.FindControl<ListBox>("TreeList")!;
            await ClickTreeRowAsync(driver, browser, model, "notes.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines &&
                                          model.SelectedRow?.Path == "notes.txt");

            WindowDriver.Press(browser, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.History);
            await FocusTreeRowAsync(driver, tree, model.SelectedRow!);
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Contents && !model.IsContentsLoading &&
                                          model.HasContentsLines && control.IsFocused);

            WindowDriver.Press(browser, PhysicalKey.Digit3, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Blame && model.Blame is { State: BlameState.Ready });
            var blameControl = browser.FindControl<BlameView>("BlameHost")!.FindControl<BlameViewControl>("BlameControl")!;
            await driver.WaitForAsync(() => blameControl.IsFocused);
            await FocusTreeRowAsync(driver, tree, model.SelectedRow!);
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Contents && !model.IsContentsLoading &&
                                          model.HasContentsLines && control.IsFocused);
            Assert.Null(model.Blame);
        });
    }

    [Fact]
    public async Task ContentsFind_StepsThroughMultipleMatchesOnOneLineAndScrollsToEach()
    {
        using var repo = new TempRepo();
        var first = new string('a', 200) + "test test TAIL";
        var third = new string('b', 180) + "test test";
        repo.WriteFile("multi.txt", first + "\nno\n" + third + "\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            var findBox = contents.FindControl<TextBox>("FindBox")!;
            await ClickTreeRowAsync(driver, browser, model, "multi.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            browser.UpdateLayout();

            WindowDriver.Press(browser, PhysicalKey.F, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.IsContentsFindVisible && findBox.IsFocused);
            findBox.Text = "test";
            await driver.WaitForAsync(() => model.ContentsFindText == "test");
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.CurrentContentsLine == 1 && model.ContentsFindStatus == "1 of 4");
            await driver.WaitForAsync(() => control.IsCharacterVisible(1, 200));

            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.CurrentContentsLine == 1 && model.ContentsFindStatus == "2 of 4");
            await driver.WaitForAsync(() => control.IsCharacterVisible(1, 205));

            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.CurrentContentsLine == 3 && model.ContentsFindStatus == "3 of 4");
            await driver.WaitForAsync(() => control.IsCharacterVisible(3, 180));

            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.CurrentContentsLine == 3 && model.ContentsFindStatus == "4 of 4");
            await driver.WaitForAsync(() => control.IsCharacterVisible(3, 185));

            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.CurrentContentsLine == 1 && model.ContentsFindStatus == "1 of 4");
            await driver.WaitForAsync(() => control.IsCharacterVisible(1, 200));

            WindowDriver.Press(browser, PhysicalKey.Enter, RawInputModifiers.Shift);
            await driver.WaitForAsync(() => model.CurrentContentsLine == 3 && model.ContentsFindStatus == "4 of 4");
            await driver.WaitForAsync(() => control.IsCharacterVisible(3, 185));

            findBox.Text = "absent";
            await driver.WaitForAsync(() => model.ContentsFindText == "absent");
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.ContentsFindStatus == "No matches");
        });
    }

    [Fact]
    public async Task ContentsFindButtons_UseMouseAndKeyboardAndKeepFindFocus()
    {
        using var repo = new TempRepo();
        repo.WriteFile("notes.txt", "alpha\nneedle one\nbeta\nneedle two\nneedle three\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            var findBox = contents.FindControl<TextBox>("FindBox")!;
            var previous = contents.FindControl<Button>("PreviousMatchButton")!;
            var next = contents.FindControl<Button>("NextMatchButton")!;
            await ClickTreeRowAsync(driver, browser, model, "notes.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            browser.UpdateLayout();

            WindowDriver.Press(browser, PhysicalKey.F, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.IsContentsFindVisible && findBox.IsFocused);
            Assert.True(previous.IsEffectivelyVisible);
            Assert.True(next.IsEffectivelyVisible);
            Assert.Equal("Previous match", AutomationProperties.GetName(previous));
            Assert.Equal("Next match", AutomationProperties.GetName(next));
            Assert.Equal("Previous match (Shift+Enter, Shift+F3)", ToolTip.GetTip(previous));
            Assert.Equal("Next match (Enter, F3)", ToolTip.GetTip(next));
            Assert.False(previous.IsEffectivelyEnabled);
            Assert.False(next.IsEffectivelyEnabled);

            findBox.Text = "needle";
            await driver.WaitForAsync(() => model.ContentsFindText == "needle");
            Assert.True(previous.IsEffectivelyEnabled);
            Assert.True(next.IsEffectivelyEnabled);

            Assert.True(findBox.Focus());
            await driver.WaitForAsync(() => findBox.IsFocused);
            WindowDriver.Press(browser, PhysicalKey.Tab);
            await driver.WaitForAsync(() => previous.IsFocused);
            WindowDriver.Press(browser, PhysicalKey.Tab);
            await driver.WaitForAsync(() => next.IsFocused);
            Assert.True(findBox.Focus());
            await driver.WaitForAsync(() => findBox.IsFocused);

            WindowDriver.Click(next);
            await driver.WaitForAsync(() => model.ContentsFindStatus == "1 of 3" && model.CurrentContentsLine == 2);
            Assert.True(findBox.IsFocused);

            WindowDriver.Click(next);
            await driver.WaitForAsync(() => model.ContentsFindStatus == "2 of 3" && model.CurrentContentsLine == 4);
            Assert.True(findBox.IsFocused);

            WindowDriver.Click(previous);
            await driver.WaitForAsync(() => model.ContentsFindStatus == "1 of 3" && model.CurrentContentsLine == 2);
            Assert.True(findBox.IsFocused);

            Assert.True(previous.Focus());
            await driver.WaitForAsync(() => previous.IsFocused);
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.ContentsFindStatus == "3 of 3" && model.CurrentContentsLine == 5);
            Assert.True(previous.IsFocused);

            Assert.True(next.Focus());
            await driver.WaitForAsync(() => next.IsFocused);
            WindowDriver.Press(browser, PhysicalKey.Space);
            await driver.WaitForAsync(() => model.ContentsFindStatus == "1 of 3" && model.CurrentContentsLine == 2);
            Assert.True(next.IsFocused);

            WindowDriver.Press(browser, PhysicalKey.F3);
            await driver.WaitForAsync(() => model.ContentsFindStatus == "2 of 3" && model.CurrentContentsLine == 4);
            Assert.True(next.IsFocused);
            WindowDriver.Press(browser, PhysicalKey.F3, RawInputModifiers.Shift);
            await driver.WaitForAsync(() => model.ContentsFindStatus == "1 of 3" && model.CurrentContentsLine == 2);
            Assert.True(next.IsFocused);

            Assert.True(findBox.Focus());
            await driver.WaitForAsync(() => findBox.IsFocused);
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.ContentsFindStatus == "2 of 3" && model.CurrentContentsLine == 4);
            WindowDriver.Press(browser, PhysicalKey.Enter, RawInputModifiers.Shift);
            await driver.WaitForAsync(() => model.ContentsFindStatus == "1 of 3" && model.CurrentContentsLine == 2);
            Assert.True(findBox.IsFocused);

            Assert.True(next.Focus());
            await driver.WaitForAsync(() => next.IsFocused);
            WindowDriver.Press(browser, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !model.IsContentsFindVisible && control.IsFocused);
        });
    }

    [Fact]
    public async Task ContentsFindButtons_StateFollowsQueryMatchesAndFileSwitch()
    {
        using var repo = new TempRepo();
        repo.WriteFile("notes.txt", "alpha\nneedle one\nbeta\nneedle two\n");
        repo.WriteFile("other.txt", "gamma\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var findBox = contents.FindControl<TextBox>("FindBox")!;
            var previous = contents.FindControl<Button>("PreviousMatchButton")!;
            var next = contents.FindControl<Button>("NextMatchButton")!;
            await ClickTreeRowAsync(driver, browser, model, "notes.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            browser.UpdateLayout();
            WindowDriver.Press(browser, PhysicalKey.F, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.IsContentsFindVisible && findBox.IsFocused);
            Assert.False(previous.IsEffectivelyEnabled);
            Assert.False(next.IsEffectivelyEnabled);

            findBox.Text = "absent";
            await driver.WaitForAsync(() => model.ContentsFindText == "absent");
            Assert.True(previous.IsEffectivelyEnabled);
            Assert.True(next.IsEffectivelyEnabled);
            WindowDriver.Click(next);
            await driver.WaitForAsync(() => model.ContentsFindStatus == "No matches");
            Assert.False(previous.IsEffectivelyEnabled);
            Assert.False(next.IsEffectivelyEnabled);
            Assert.True(findBox.IsFocused);

            findBox.Text = "beta";
            await driver.WaitForAsync(() => model.ContentsFindText == "beta");
            Assert.Equal(string.Empty, model.ContentsFindStatus);
            Assert.True(previous.IsEffectivelyEnabled);
            Assert.True(next.IsEffectivelyEnabled);
            WindowDriver.Click(next);
            await driver.WaitForAsync(() => model.ContentsFindStatus == "1 of 1" && model.CurrentContentsLine == 3);
            Assert.True(previous.IsEffectivelyEnabled);
            Assert.True(next.IsEffectivelyEnabled);
            WindowDriver.Click(next);
            await driver.WaitForAsync(() => model.ContentsFindStatus == "1 of 1");
            Assert.True(findBox.IsFocused);

            findBox.Text = "needle";
            await driver.WaitForAsync(() => model.ContentsFindText == "needle");
            WindowDriver.Click(next);
            await driver.WaitForAsync(() => model.ContentsFindStatus == "2 of 2" && model.CurrentContentsLine == 4);
            Assert.True(previous.IsEffectivelyEnabled);
            Assert.True(next.IsEffectivelyEnabled);

            findBox.Text = string.Empty;
            await driver.WaitForAsync(() => model.ContentsFindText == string.Empty);
            Assert.False(previous.IsEffectivelyEnabled);
            Assert.False(next.IsEffectivelyEnabled);

            findBox.Text = "needle";
            await driver.WaitForAsync(() => model.ContentsFindText == "needle");
            WindowDriver.Click(next);
            await driver.WaitForAsync(() => model.ContentsFindStatus == "1 of 2");

            await ClickTreeRowAsync(driver, browser, model, "other.txt");
            await driver.WaitForAsync(() => model.SelectedRow?.Path == "other.txt" && !model.IsContentsLoading &&
                                          model.HasContentsLines && !model.IsContentsFindVisible);
            WindowDriver.Press(browser, PhysicalKey.F, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.IsContentsFindVisible && findBox.IsFocused);
            Assert.Equal(string.Empty, model.ContentsFindText);
            Assert.False(previous.IsEffectivelyEnabled);
            Assert.False(next.IsEffectivelyEnabled);

            findBox.Text = "gamma";
            await driver.WaitForAsync(() => model.ContentsFindText == "gamma");
            WindowDriver.Click(next);
            await driver.WaitForAsync(() => model.ContentsFindStatus == "1 of 1" && model.CurrentContentsLine == 1);
            Assert.True(previous.IsEffectivelyEnabled);
            Assert.True(next.IsEffectivelyEnabled);
        });
    }

    private static async Task FocusTreeRowAsync(
        WindowDriver driver, ListBox tree, RepoTreeRow row)
    {
        tree.ScrollIntoView(row);
        tree.UpdateLayout();
        var item = Assert.IsType<ListBoxItem>(tree.ContainerFromItem(row));
        Assert.True(item.Focus());
        await driver.WaitForAsync(() => tree.IsKeyboardFocusWithin);
    }

    private static async Task WaitForClipboardAsync(IClipboard clipboard, string expected)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (await clipboard.TryGetTextAsync() != expected && watch.Elapsed < TimeSpan.FromSeconds(10))
        {
            await Task.Delay(2);
        }

        Assert.Equal(expected, await clipboard.TryGetTextAsync());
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
                "i", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 13, Brushes.Black).WidthIncludingTrailingWhitespace;
            var wide = new FormattedText(
                "W", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 13, Brushes.Black).WidthIncludingTrailingWhitespace;
            if (Math.Abs(wide - narrow) > 0.5)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("No proportional font is available.");
    }

    private static async Task RevealAllClustersAsync(
        WindowDriver driver,
        BlameViewControl control,
        IReadOnlyList<(int Index, int Length)> positions)
    {
        foreach (var (index, length) in positions)
        {
            control.ScrollToMatch(1, index, length);
            await driver.WaitForAsync(() => control.IsCharacterVisible(1, index));
            Assert.True(control.IsCharacterVisible(1, index + length - 1));
            Assert.True(control.IsCharacterVisible(1, index + (length / 2)));
        }
    }

    [Fact]
    public async Task BlameSelection_MenuCopyAndEscape()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "alpha beta\ngamma\ndelta\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var blameHost = browser.FindControl<BlameView>("BlameHost")!;
            var control = blameHost.FindControl<BlameViewControl>("BlameControl")!;
            var clipboard = TopLevel.GetTopLevel(browser)!.Clipboard!;
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            WindowDriver.Press(browser, PhysicalKey.Digit3, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.Blame is { State: BlameState.Ready } && control.IsFocused);

            var menu = Assert.IsType<MenuFlyout>(control.ContextFlyout);
            MenuItem Item(string header) => menu.Items.OfType<MenuItem>().Single(item => (string)item.Header! == header);
            WindowDriver.Press(browser, PhysicalKey.F10, RawInputModifiers.Shift);
            await driver.WaitForAsync(() => menu.IsOpen);
            Assert.False(Item("Copy").IsEnabled);
            Item("Select all").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.Hide();
            Assert.Equal("alpha beta\ngamma\ndelta", control.SelectedText);

            control.Focus();
            WindowDriver.Press(browser, PhysicalKey.C, WindowDriver.PlatformModifier);
            await WaitForClipboardAsync(clipboard, "alpha beta\ngamma\ndelta");

            WindowDriver.Press(browser, PhysicalKey.Escape);
            Assert.False(control.HasSelection);
            Assert.Equal(BrowserDetailMode.Blame, model.DetailMode);
            WindowDriver.Press(browser, PhysicalKey.Escape);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Contents);
        });
    }

    [Fact]
    public async Task ContentsSelection_MenuKeysEscapeAndBlameThisLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "alpha beta\ngamma\ndelta\n");
        repo.WriteFile("b.txt", "other\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
            var menu = control.ContextMenu!;
            var clipboard = TopLevel.GetTopLevel(browser)!.Clipboard!;
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            control.Focus();
            browser.UpdateLayout();
            MenuItem Item(string header) => menu.Items.OfType<MenuItem>().Single(item => (string)item.Header! == header);
            Point At(int line, int column) => control.TextSurfaceForTests
                .TranslatePoint(control.PointOfCharacterForTests(line, column) + new Point(1, 0), browser)!.Value;
            void RightClick(Point point)
            {
                browser.MouseDown(point, MouseButton.Right);
                browser.MouseUp(point, MouseButton.Right);
            }

            RightClick(At(2, 1));
            await driver.WaitForAsync(() => menu.IsOpen);
            Assert.False(Item("Copy").IsEnabled);
            Assert.True(Item("Copy line").IsEnabled);
            Assert.True(Item("Blame this line").IsEnabled);
            Item("Copy line").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await WaitForClipboardAsync(clipboard, "gamma");
            menu.Close();

            control.Focus();
            WindowDriver.Press(browser, PhysicalKey.A, WindowDriver.PlatformModifier);
            RightClick(At(1, 2));
            await driver.WaitForAsync(() => menu.IsOpen);
            Assert.Equal("alpha beta\ngamma\ndelta", control.SelectedText);
            Assert.True(Item("Copy").IsEnabled);
            menu.Close();
            control.Focus();
            WindowDriver.Press(browser, PhysicalKey.C, WindowDriver.PlatformModifier);
            await WaitForClipboardAsync(clipboard, "alpha beta\ngamma\ndelta");

            WindowDriver.Press(browser, PhysicalKey.ContextMenu);
            await driver.WaitForAsync(() => menu.IsOpen);
            menu.Close();
            control.Focus();
            WindowDriver.Press(browser, PhysicalKey.F10, RawInputModifiers.Shift);
            await driver.WaitForAsync(() => menu.IsOpen);
            menu.Close();
            control.Focus();

            WindowDriver.Press(browser, PhysicalKey.F, WindowDriver.PlatformModifier);
            var findBox = contents.FindControl<TextBox>("FindBox")!;
            await driver.WaitForAsync(() => findBox.IsFocused);
            control.Focus();
            WindowDriver.Press(browser, PhysicalKey.Escape);
            Assert.False(control.HasSelection);
            Assert.True(model.IsContentsFindVisible);
            WindowDriver.Press(browser, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !model.IsContentsFindVisible);

            control.Focus();
            WindowDriver.Press(browser, PhysicalKey.A, WindowDriver.PlatformModifier);
            await ClickTreeRowAsync(driver, browser, model, "b.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.ContentsLines is ["other"]);
            Assert.False(control.HasSelection);

            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.ContentsLines is { Count: 3 });
            browser.UpdateLayout();
            RightClick(At(3, 0));
            await driver.WaitForAsync(() => menu.IsOpen);
            Item("Blame this line").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.Close();
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Blame && model.Blame is not null);
            var blame = model.Blame!;
            await driver.WaitForAsync(() => blame.State == BlameState.Ready && blame.CurrentLine == 3);
        });
    }

    [Fact]
    public async Task ControlledContents_KeyboardEntryAndAsyncFocusRequests()
    {
        using var repo = new TempRepo();
        repo.WriteFile("folder/first.txt", "first\n");
        repo.WriteFile("folder/second.txt", "second\n");
        repo.WriteFile("folder/binary.bin", "bin");
        repo.WriteFile("other.txt", "other\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var calls = new List<ControlledReadCall>();
            var browser = await OpenControlledBrowserAsync(driver, repo, (oid, size, maxBytes, token) =>
            {
                var call = new ControlledReadCall(oid, size, maxBytes, token);
                calls.Add(call);
                return call.Source.Task;
            });
            try
            {
                var model = browser.Model;
                var contents = browser.Window.FindControl<RepoContentsView>("ContentsView")!;
                var control = contents.FindControl<BlameViewControl>("ContentsControl")!;
                var loadingHint = contents.FindControl<TextBlock>("LoadingHint")!;
                var refButton = browser.Window.FindControl<Button>("RefPickerButton")!;
                var treeList = browser.Window.FindControl<ListBox>("TreeList")!;
                await model.SelectPathAsync("folder");
                await driver.WaitForAsync(() => model.SelectedRow?.Path == "folder" &&
                                              !model.IsContentsLoading && model.ContentsEntries.Count == 3);

                var folderList = contents.FindControl<ListBox>("FolderList")!;
                var first = model.ContentsEntries.Single(entry => entry.Name == "first.txt");
                folderList.SelectedItem = first;
                folderList.ScrollIntoView(first);
                folderList.UpdateLayout();
                var firstItem = Assert.IsType<ListBoxItem>(folderList.ContainerFromItem(first));
                Assert.True(firstItem.Focus());
                WindowDriver.Press(browser.Window, PhysicalKey.Enter);
                await driver.WaitForAsync(() => model.SelectedRow?.Path == "folder/first.txt" &&
                                              model.IsContentsLoading && calls.Count == 1);
                await driver.WaitForAsync(() => loadingHint.IsEffectivelyVisible);
                Assert.True(model.ShowContentsLoading);
                Assert.False(control.IsFocused);
                calls[0].Source.SetResult(new BlobContent(BlobContentKind.Text, "first\n", 6));
                await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines &&
                                              control.IsFocused);
                Assert.Equal(["first"], model.ContentsLines);
                Assert.False(loadingHint.IsEffectivelyVisible);

                await model.SelectPathAsync("folder");
                await driver.WaitForAsync(() => model.SelectedRow?.Path == "folder" &&
                                              !model.IsContentsLoading && model.ContentsEntries.Count == 3);
                folderList = contents.FindControl<ListBox>("FolderList")!;
                var second = model.ContentsEntries.Single(entry => entry.Name == "second.txt");
                folderList.SelectedItem = second;
                folderList.ScrollIntoView(second);
                folderList.UpdateLayout();
                var secondItem = Assert.IsType<ListBoxItem>(folderList.ContainerFromItem(second));
                Assert.True(secondItem.Focus());
                WindowDriver.Press(browser.Window, PhysicalKey.Enter);
                await driver.WaitForAsync(() => model.SelectedRow?.Path == "folder/second.txt" &&
                                              model.IsContentsLoading && calls.Count == 2);
                Assert.True(refButton.Focus());
                await driver.WaitForAsync(() => refButton.IsFocused);
                calls[1].Source.SetResult(new BlobContent(BlobContentKind.Text, "second\n", 7));
                await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
                Assert.True(refButton.IsFocused);
                Assert.False(control.IsFocused);
                Assert.Equal(["second"], model.ContentsLines);

                await model.SelectPathAsync("folder");
                await driver.WaitForAsync(() => model.SelectedRow?.Path == "folder" &&
                                              !model.IsContentsLoading && model.ContentsEntries.Count == 3);
                folderList = contents.FindControl<ListBox>("FolderList")!;
                var binary = model.ContentsEntries.Single(entry => entry.Name == "binary.bin");
                folderList.SelectedItem = binary;
                folderList.ScrollIntoView(binary);
                folderList.UpdateLayout();
                var binaryItem = Assert.IsType<ListBoxItem>(folderList.ContainerFromItem(binary));
                Assert.True(binaryItem.Focus());
                WindowDriver.Press(browser.Window, PhysicalKey.Enter);
                await driver.WaitForAsync(() => model.SelectedRow?.Path == "folder/binary.bin" &&
                                              model.IsContentsLoading && calls.Count == 3);
                calls[2].Source.SetResult(new BlobContent(BlobContentKind.Binary, string.Empty, 3));
                await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsMessage);
                Assert.Equal("Binary file", model.ContentsMessage);
                Assert.True(contents.IsFocused);
                Assert.False(control.IsFocused);

                var other = model.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "other.txt");
                treeList.ScrollIntoView(other);
                treeList.UpdateLayout();
                var otherItem = Assert.IsType<ListBoxItem>(treeList.ContainerFromItem(other));
                Assert.True(otherItem.Focus());
                model.SelectedRow = other;
                await driver.WaitForAsync(() => model.IsContentsLoading && calls.Count == 4);
                calls[3].Source.SetResult(new BlobContent(BlobContentKind.Text, "other\n", 6));
                await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
                Assert.Equal(["other"], model.ContentsLines);
                Assert.True(treeList.IsKeyboardFocusWithin);
                Assert.False(control.IsFocused);
            }
            finally
            {
                await browser.CloseAsync(driver);
            }
        });
    }

    [Fact]
    public async Task RefChange_ReloadsContentsAndBlameAtTheFixedCommit()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "old\n");
        repo.Commit("First");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Branch("old");
        repo.WriteFile("a.txt", "new\n");
        repo.Commit("Second");
        var second = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 2);
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            Assert.Equal(["new"], model.ContentsLines);

            await SelectRefTextAsync(driver, browser, model, "refs/heads/old");
            await driver.WaitForAsync(() => model.Reference == "refs/heads/old" && model.CommitSha == first &&
                                          !model.IsContentsLoading);
            Assert.Equal(["old"], model.ContentsLines);

            WindowDriver.Press(browser, PhysicalKey.Digit3, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Blame && model.Blame is not null);
            var blame = model.Blame!;
            await driver.WaitForAsync(() => blame.State == BlameState.Ready);
            Assert.Equal($"at {first[..7]}", blame.RevisionText);
            Assert.Equal(["old"], blame.Lines);

            await SelectRefTextAsync(driver, browser, model, second);
            await driver.WaitForAsync(() => model.Reference == second && model.CommitSha == second);
            await driver.WaitForAsync(() => model.Blame == blame && blame.State == BlameState.Ready &&
                                          blame.RevisionText == $"at {second[..7]}");
            Assert.Equal(["new"], blame.Lines);
            Assert.All(blame.Model!.Commits, commit => Assert.Equal(second, commit.Sha));
        });
    }

    [Fact]
    public async Task Optimize_FromBlame_AddressesTheBrowserTab_AndClosedTabIsNoOp()
    {
        using var firstRepo = new TempRepo();
        firstRepo.WriteFile("a.txt", "one\ntwo\n");
        firstRepo.Commit("First");
        using var secondRepo = new TempRepo();
        secondRepo.WriteFile("b.txt", "b\n");
        secondRepo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var firstTab = await driver.OpenAsync(firstRepo, commits: 1);
            var (browser, model) = await OpenBrowserOnActiveTabAsync(driver);
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            WindowDriver.Press(browser, PhysicalKey.Digit3, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Blame && model.Blame is not null);
            var blame = model.Blame!;
            await driver.WaitForAsync(() => blame.State == BlameState.Ready);

            var secondTab = await driver.OpenAsync(secondRepo, commits: 1);
            Assert.NotSame(firstTab, secondTab);
            Assert.Same(secondTab, driver.ViewModel.ActiveTab);

            blame.OptimizeCommand.Execute(null);
            await driver.WaitForAsync(() => firstTab.Health.LastHealthReport.StartsWith("Repository optimized", StringComparison.Ordinal));
            Assert.Same(firstTab, driver.ViewModel.ActiveTab);

            driver.ViewModel.CloseTab(firstTab);
            await driver.WaitForAsync(() => !driver.ViewModel.Tabs.Contains(firstTab));
            await driver.WaitForAsync(() => FindBrowserOrDefault() is null);
            var status = driver.ViewModel.StatusMessage;
            await ((MainWindow)driver.Window).OptimizeRepositoryFromBrowserAsync(firstTab);
            Assert.Equal(status, driver.ViewModel.StatusMessage);
            Assert.DoesNotContain(firstTab, driver.ViewModel.Tabs);
        });
    }

    [Fact]
    public async Task ClosingWindowOrTab_WithBlameAndContents_StopsBlameAndClosesWindow()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\ntwo\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var (browser, model) = await OpenBrowserOnActiveTabAsync(driver);
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
            WindowDriver.Press(browser, PhysicalKey.Digit3, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Blame && model.Blame is not null);
            var blame = model.Blame!;
            await driver.WaitForAsync(() => blame.State == BlameState.Ready);

            WindowDriver.Press(browser, PhysicalKey.W, WindowDriver.PlatformModifier);
            await driver.ConfirmCloseAsync(browser);
            await driver.WaitForAsync(() => FindBrowserOrDefault() is null);
            Assert.Equal(BlameState.Idle, blame.State);
            Assert.Null(blame.Lines);
            Assert.Null(blame.Model);
            Assert.Null(model.Blame);
            Assert.Null(model.ContentsLines);
            Assert.Contains(tab, driver.ViewModel.Tabs);

            var (secondBrowser, secondModel) = await OpenBrowserOnActiveTabAsync(driver);
            await ClickTreeRowAsync(driver, secondBrowser, secondModel, "a.txt");
            await driver.WaitForAsync(() => !secondModel.IsContentsLoading && secondModel.HasContentsLines);
            WindowDriver.Press(secondBrowser, PhysicalKey.Digit3, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => secondModel.DetailMode == BrowserDetailMode.Blame && secondModel.Blame is not null);
            var secondBlame = secondModel.Blame!;
            await driver.WaitForAsync(() => secondBlame.State == BlameState.Ready);

            driver.ViewModel.CloseTab(tab);
            await driver.WaitForAsync(() => FindBrowserOrDefault() is null);
            Assert.Equal(BlameState.Idle, secondBlame.State);
            Assert.Null(secondBlame.Lines);
            Assert.Null(secondModel.Blame);
        });
    }

    [Fact]
    public async Task OpenAndClose20BrowserWindows_WithContentsAndBlame_ReleasesThem()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\ntwo\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            _ = await driver.OpenAsync(repo, commits: 1);
            var references = new List<WeakReference>();
            for (var i = 0; i < 20; i++)
            {
                references.AddRange(await RunBrowserCycleAsync(driver));
            }

            await driver.WaitForReleaseAsync(references);
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference[]> RunBrowserCycleAsync(WindowDriver driver)
    {
        var (browser, model) = await OpenBrowserOnActiveTabAsync(driver);
        await ClickTreeRowAsync(driver, browser, model, "a.txt");
        await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);
        var contentsLines = model.ContentsLines!;
        WindowDriver.Press(browser, PhysicalKey.Digit3, WindowDriver.PlatformModifier);
        await driver.WaitForAsync(() => model.DetailMode == BrowserDetailMode.Blame && model.Blame is not null);
        var blame = model.Blame!;
        await driver.WaitForAsync(() => blame.State == BlameState.Ready && blame.Lines is { Count: 2 });
        var references = new[]
        {
            new WeakReference(browser),
            new WeakReference(model),
            new WeakReference(model.Rows),
            new WeakReference(model.SelectedRow),
            new WeakReference(contentsLines),
            new WeakReference(blame),
            new WeakReference(blame.Lines),
            new WeakReference(blame.Model),
            new WeakReference(browser.FindControl<RepoContentsView>("ContentsView")),
            new WeakReference(browser.FindControl<BlameView>("BlameHost")),
        };

        WindowDriver.Press(browser, PhysicalKey.W, WindowDriver.PlatformModifier);
        await driver.ConfirmCloseAsync(browser);
        await driver.WaitForAsync(() => FindBrowserOrDefault() is null);
        return references;
    }

    private static async Task<(RepoBrowserWindow Browser, RepoBrowserViewModel Model)> OpenBrowserAsync(
        WindowDriver driver, TempRepo repo, int commits)
    {
        await driver.OpenAsync(repo, commits);
        return await OpenBrowserOnActiveTabAsync(driver);
    }

    private static async Task<(RepoBrowserWindow Browser, RepoBrowserViewModel Model)> OpenBrowserOnActiveTabAsync(WindowDriver driver)
    {
        driver.Press(PhysicalKey.E, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
        RepoBrowserWindow? browser = null;
        await driver.WaitForAsync(() => (browser = FindBrowserOrDefault()) is { IsActive: true });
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

    private static async Task SelectRefTextAsync(
        WindowDriver driver, RepoBrowserWindow browser, RepoBrowserViewModel model, string text)
    {
        var button = browser.FindControl<Button>("RefPickerButton")!;
        WindowDriver.Click(button);
        var input = browser.FindControl<TextBox>("RefInput")!;
        await driver.WaitForAsync(() => input.IsFocused);
        input.Text = text;
        WindowDriver.Press(browser, PhysicalKey.Enter);
        await driver.WaitForAsync(() => model.Reference == text && button.Flyout?.IsOpen == false);
    }

    private static async Task<ControlledBrowser> OpenControlledBrowserAsync(
        WindowDriver driver,
        TempRepo repo,
        Func<string, long, int, CancellationToken, Task<BlobContent>> readBlob)
    {
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var ops = new RepoTreeOps(repo.Runner);
        var host = new ControlledHost();
        var observed = new List<Task>();
        var dispatcher = new AvaloniaUiDispatcher();
        var syntax = new SyntaxService(dispatcher, HighlightFixture.CreateLoader(_ => { }), _ => { });
        var dependencies = new RepoBrowserDependencies(dispatcher, syntax, new DiffDisplayViewModel(), () => Task.CompletedTask);
        var model = new RepoBrowserViewModel(
            session, new RepoTreeCache(), host, "harbor", BrowserReference.Named("refs/heads/main"),
            _ => true,
            (value, token) => ops.ResolveCommitAsync(session.RepoPath, value, token),
            (treeish, token) => ops.ListAsync(session.RepoPath, treeish, token),
            observeChild: task =>
            {
                lock (observed)
                {
                    observed.Add(task);
                }
            },
            dependencies: dependencies,
            readBlob: readBlob);
        var window = new RepoBrowserWindow(model, BrowserWindowState.Default, 0, _ => { });
        window.Show();
        window.Activate();
        await driver.WaitForAsync(() => window.IsVisible && window.IsActive);
        await model.InitializeAsync();
        await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsEntries);
        return new ControlledBrowser(window, model, host, observed);
    }

    private static RepoBrowserWindow? FindBrowserOrDefault() =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.Windows.OfType<RepoBrowserWindow>().SingleOrDefault()
            : null;

    private sealed class ControlledHost : IRepoBrowserHost
    {
        public event Action? RefsChanged;

        public event Action? Closed;

        public bool HasSubscribers => RefsChanged is not null || Closed is not null;
    }

    private sealed class ControlledReadCall(string oid, long size, int maxBytes, CancellationToken token)
    {
        public string Oid { get; } = oid;

        public long Size { get; } = size;

        public int MaxBytes { get; } = maxBytes;

        public CancellationToken Token { get; } = token;

        public TaskCompletionSource<BlobContent> Source { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class ControlledBrowser(
        RepoBrowserWindow window,
        RepoBrowserViewModel model,
        ControlledHost host,
        List<Task> observed)
    {
        public RepoBrowserWindow Window { get; } = window;

        public RepoBrowserViewModel Model { get; } = model;

        public ControlledHost Host { get; } = host;

        public async Task CloseAsync(WindowDriver driver)
        {
            if (Window.IsVisible)
            {
                Window.Close();
                await driver.ConfirmCloseAsync(Window);
            }

            await driver.WaitForAsync(() => !Window.IsVisible && !Host.HasSubscribers);
            Task[] pending;
            lock (observed)
            {
                pending = [.. observed];
            }

            await Task.WhenAll(pending);
        }
    }
}
