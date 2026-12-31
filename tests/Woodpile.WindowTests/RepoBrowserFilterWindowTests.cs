using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.App.Views;
using Woodpile.Git.Ops;
using Woodpile.Git.Model;
using Woodpile.Tests.App.Highlighting;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RepoBrowserFilterWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task Shortcut_FocusesFilter_EscRestoresTreeSelectionScrollAndFocus()
    {
        using var repo = new TempRepo();
        for (var index = 0; index < 40; index++)
        {
            repo.WriteFile($"file-{index:D3}.txt", $"{index}\n");
        }

        repo.WriteFile("src/deep/target.cs", "class Target {}\n");
        repo.Commit("First");

        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var tree = browser.FindControl<ListBox>("TreeList")!;
            var filterBox = browser.FindControl<TextBox>("FilterBox")!;
            var filterList = browser.FindControl<ListBox>("FilterList")!;
            await driver.WaitForAsync(() => model.Rows.Count == 41 && tree.ItemCount == 41);
            await driver.WaitForAsync(() => tree.Scroll is { Extent.Height: > 0 } scroll && scroll.Extent.Height > scroll.Viewport.Height + 100);

            var row = model.Rows.Cast<RepoTreeRow>().Single(entry => entry.Path == "file-020.txt");
            tree.ScrollIntoView(row);
            tree.UpdateLayout();
            await driver.WaitForAsync(() => tree.ContainerFromItem(row) is ListBoxItem);
            WindowDriver.Click(Assert.IsType<ListBoxItem>(tree.ContainerFromItem(row)));
            await driver.WaitForAsync(() => model.SelectedRow?.Path == "file-020.txt" && tree.IsKeyboardFocusWithin);
            tree.Scroll!.Offset = new Vector(0, 100);
            browser.UpdateLayout();
            var savedOffset = tree.Scroll.Offset.Y;
            Assert.True(savedOffset > 0);

            WindowDriver.Press(browser, PhysicalKey.P);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.False(model.IsFilterActive);
            Assert.False(filterBox.IsFocused);

            WindowDriver.Press(browser, PhysicalKey.P, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => filterBox.IsFocused);
            Assert.Equal("Filter files", AutomationProperties.GetName(filterBox));
            Assert.Equal("Filter files…", filterBox.PlaceholderText);
            Assert.NotNull(ToolTip.GetTip(filterBox));

            browser.KeyTextInput("file-02");
            await driver.WaitForAsync(() => filterBox.Text == "file-02" && model.FilterResults.Count == 10 && !model.IsFilterLoading);
            await driver.WaitForAsync(() => filterList.IsEffectivelyVisible && !tree.IsEffectivelyVisible);
            Assert.True(model.IsFilterActive);
            Assert.Equal(10, filterList.ItemCount);

            WindowDriver.Press(browser, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !model.IsFilterActive && filterBox.Text == string.Empty && tree.IsEffectivelyVisible);
            await driver.WaitForAsync(() => tree.IsKeyboardFocusWithin);
            Assert.Equal("file-020.txt", model.SelectedRow?.Path);
            browser.UpdateLayout();
            await driver.WaitForAsync(() => Math.Abs(tree.Scroll!.Offset.Y - savedOffset) <= 1,
                () => $"tree scroll {tree.Scroll?.Offset.Y} was {savedOffset}");
        });
    }

    [Fact]
    public async Task EnterClickAndDoubleClick_RevealFileExpandOnlyItsChainAndShowContents()
    {
        using var repo = new TempRepo();
        repo.WriteFile("src/deep/target.cs", "class Target {}\n");
        repo.WriteFile("docs/target.md", "target docs\n");
        repo.WriteFile("README.md", "readme\n");
        repo.Commit("First");

        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 1);
            var tree = browser.FindControl<ListBox>("TreeList")!;
            var filterBox = browser.FindControl<TextBox>("FilterBox")!;
            var filterList = browser.FindControl<ListBox>("FilterList")!;

            WindowDriver.Press(browser, PhysicalKey.P, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => filterBox.IsFocused);
            browser.KeyTextInput("deep");
            await driver.WaitForAsync(() => model.IsFilterActive && model.FilterResults.Count == 1 && !model.IsFilterLoading);
            var match = Assert.Single(model.FilterResults);
            Assert.Equal("src/deep/target.cs", match.Path);
            await driver.WaitForAsync(() => filterList.ItemCount == 1 && filterList.ContainerFromItem(match) is ListBoxItem);
            var text = filterList.ContainerFromItem(match)!.GetVisualDescendants().OfType<TextBlock>()
                .Single(block => block.Text == "src/deep/target.cs");
            Assert.Equal("src/deep/target.cs", ToolTip.GetTip(text));

            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => !model.IsFilterActive && model.SelectedRow?.Path == "src/deep/target.cs" && tree.IsKeyboardFocusWithin);
            Assert.Equal(BrowserDetailMode.Contents, model.DetailMode);
            Assert.True(model.Rows.Cast<RepoTreeRow>().Single(entry => entry.Path == "src").IsExpanded);
            Assert.True(model.Rows.Cast<RepoTreeRow>().Single(entry => entry.Path == "src/deep").IsExpanded);
            await driver.WaitForAsync(() => model.HasContentsLines);

            WindowDriver.Press(browser, PhysicalKey.P, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => filterBox.IsFocused);
            browser.KeyTextInput("target");
            await driver.WaitForAsync(() => model.FilterResults.Count == 2 && !model.IsFilterLoading);
            WindowDriver.Press(browser, PhysicalKey.ArrowDown);
            await driver.WaitForAsync(() => filterList.IsKeyboardFocusWithin && model.FilterSelectedMatch?.Path == "docs/target.md");
            WindowDriver.Press(browser, PhysicalKey.ArrowDown);
            await driver.WaitForAsync(() => model.FilterSelectedMatch?.Path == "src/deep/target.cs");
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => !model.IsFilterActive && model.SelectedRow?.Path == "src/deep/target.cs");

            WindowDriver.Press(browser, PhysicalKey.P, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => filterBox.IsFocused);
            browser.KeyTextInput("docs");
            await driver.WaitForAsync(() => model.FilterResults.Count == 1 && !model.IsFilterLoading);
            var docsContainer = await RowContainerAsync(driver, filterList, model.FilterResults[0]);
            WindowDriver.Click(docsContainer);
            await driver.WaitForAsync(() => !model.IsFilterActive && model.SelectedRow?.Path == "docs/target.md");
            var readmeRow = model.Rows.Cast<RepoTreeRow>().Single(row => row.Path == "README.md");
            var readmeTreeContainer = await RowContainerAsync(driver, tree, readmeRow);
            WindowDriver.Click(readmeTreeContainer);
            await driver.WaitForAsync(() => model.SelectedRow?.Path == "README.md");

            WindowDriver.Press(browser, PhysicalKey.P, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => filterBox.IsFocused);
            browser.KeyTextInput("README");
            await driver.WaitForAsync(() => model.FilterResults.Count == 1 && !model.IsFilterLoading);
            var readme = await RowContainerAsync(driver, filterList, model.FilterResults[0]);
            WindowDriver.Click(readme, times: 2);
            await driver.WaitForAsync(() => !model.IsFilterActive && model.SelectedRow?.Path == "README.md");
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal("README.md", model.SelectedRow?.Path);
            Assert.False(model.IsFilterActive);
        });
    }

    [Fact]
    public async Task PendingReplacement_EnterAndClickDoNotActivateOldResult()
    {
        using var repo = new TempRepo();
        repo.WriteFile("old.txt", "old");
        repo.Commit("First");
        var ui = new HeldTimersDispatcher();
        await app.RunAsync(async driver =>
        {
            await using var browser = await OpenControlledBrowserAsync(driver, repo, ui: ui);
            var window = browser.Window;
            var model = browser.Model;
            var filterBox = window.FindControl<TextBox>("FilterBox")!;
            var filterList = window.FindControl<ListBox>("FilterList")!;
            WindowDriver.Press(window, PhysicalKey.P, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => filterBox.IsFocused);
            window.KeyTextInput("old");
            await driver.WaitForAsync(() => model.FilterResults.Count == 1 && !model.IsFilterLoading);
            var old = await RowContainerAsync(driver, filterList, model.FilterResults[0]);

            // The new results must not replace the old row before the key and the click.
            ui.HoldTimers = true;
            filterBox.Text = "missing";
            WindowDriver.Press(window, PhysicalKey.Enter);
            WindowDriver.Click(old);
            Assert.Equal("missing", model.FilterText);
            Assert.True(model.IsRootSelected);
            ui.HoldTimers = false;
            await driver.WaitForAsync(() => model.HasNoFilterMatches);
        });
    }

    [Fact]
    public async Task NewSearch_SupersedesSlowRevealAndKeepsNewSelectionAndFocus()
    {
        using var repo = new TempRepo();
        repo.WriteFile("folder/old.txt", "old");
        repo.WriteFile("new.txt", "new");
        repo.Commit("First");
        var folderOid = repo.Run("rev-parse", "HEAD:folder").StandardOutput.Trim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ops = new RepoTreeOps(repo.Runner);
        async Task<IReadOnlyList<TreeEntry>> List(string tree, CancellationToken token)
        {
            if (tree == folderOid)
            {
                started.TrySetResult();
                await gate.Task.WaitAsync(token);
            }
            return await ops.ListAsync(repo.RepoPath, tree, token);
        }

        await app.RunAsync(async driver =>
        {
            await using var browser = await OpenControlledBrowserAsync(driver, repo, list: List);
            var window = browser.Window;
            var model = browser.Model;
            var filterBox = window.FindControl<TextBox>("FilterBox")!;
            var tree = window.FindControl<ListBox>("TreeList")!;
            WindowDriver.Press(window, PhysicalKey.P, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => filterBox.IsFocused);
            window.KeyTextInput("old");
            await driver.WaitForAsync(() => model.FilterResults.Count == 1 && !model.IsFilterLoading);
            WindowDriver.Press(window, PhysicalKey.Enter);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));

            WindowDriver.Press(window, PhysicalKey.P, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => filterBox.IsFocused);
            window.KeyTextInput("new");
            await driver.WaitForAsync(() => model.FilterResults.Count == 1 && model.FilterResults[0].Path == "new.txt");
            WindowDriver.Press(window, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.SelectedPath == "new.txt" && tree.IsKeyboardFocusWithin);
            gate.SetResult();
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal("new.txt", model.SelectedPath);
            Assert.True(tree.IsKeyboardFocusWithin);
        });
    }

    [Fact]
    public async Task DoubleClick_SlowRevealStillFocusesTree()
    {
        using var repo = new TempRepo();
        repo.WriteFile("folder/target.txt", "target");
        repo.Commit("First");
        var folderOid = repo.Run("rev-parse", "HEAD:folder").StandardOutput.Trim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ops = new RepoTreeOps(repo.Runner);
        async Task<IReadOnlyList<TreeEntry>> List(string tree, CancellationToken token)
        {
            if (tree == folderOid)
            {
                started.TrySetResult();
                await gate.Task.WaitAsync(token);
            }
            return await ops.ListAsync(repo.RepoPath, tree, token);
        }

        await app.RunAsync(async driver =>
        {
            await using var browser = await OpenControlledBrowserAsync(driver, repo, list: List);
            var window = browser.Window;
            var model = browser.Model;
            var filterBox = window.FindControl<TextBox>("FilterBox")!;
            var filterList = window.FindControl<ListBox>("FilterList")!;
            var tree = window.FindControl<ListBox>("TreeList")!;
            WindowDriver.Press(window, PhysicalKey.P, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => filterBox.IsFocused);
            window.KeyTextInput("target");
            await driver.WaitForAsync(() => model.FilterResults.Count == 1 && !model.IsFilterLoading);
            var row = await RowContainerAsync(driver, filterList, model.FilterResults[0]);
            WindowDriver.Click(row, times: 2);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            gate.SetResult();
            await driver.WaitForAsync(() => model.SelectedPath == "folder/target.txt" && tree.IsKeyboardFocusWithin);
        });
    }

    [Fact]
    public async Task RefreshBeforeQueuedActivationFocus_DoesNotFocusRefreshedTree()
    {
        using var repo = new TempRepo();
        repo.WriteFile("target.txt", "target");
        repo.Commit("First");
        var ops = new RepoTreeOps(repo.Runner);
        var calls = 0;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<string> Resolve(string reference, CancellationToken token)
        {
            if (++calls == 2)
            {
                started.TrySetResult();
                await gate.Task.WaitAsync(token);
            }
            return await ops.ResolveCommitAsync(repo.RepoPath, reference, token);
        }
        await app.RunAsync(async driver =>
        {
            await using var browser = await OpenControlledBrowserAsync(driver, repo, resolve: Resolve);
            var window = browser.Window;
            var model = browser.Model;
            var filterBox = window.FindControl<TextBox>("FilterBox")!;
            var tree = window.FindControl<ListBox>("TreeList")!;
            WindowDriver.Press(window, PhysicalKey.P, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => filterBox.IsFocused);
            window.KeyTextInput("target");
            await driver.WaitForAsync(() => model.FilterResults.Count == 1 && !model.IsFilterLoading);
            Task? refresh = null;
            model.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(RepoBrowserViewModel.SelectedRow) && model.SelectedPath == "target.txt"
                    && refresh is null)
                {
                    Dispatcher.UIThread.Post(() => refresh = model.RefreshAsync(), DispatcherPriority.Send);
                }
            };
            WindowDriver.Press(window, PhysicalKey.Enter);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.False(tree.IsKeyboardFocusWithin);
            gate.SetResult();
            await refresh!;
        });
    }

    [Fact]
    public async Task Submodule_FromFilter_IsSelectedButNotExpanded()
    {
        using var repo = new TempRepo();
        repo.WriteFile("src/a.txt", "a\n");
        repo.Commit("First");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("update-index", "--add", "--cacheinfo", "160000", head, "vendor/sub");
        repo.Run("commit", "--quiet", "-m", "Add gitlink");

        await app.RunAsync(async driver =>
        {
            var (browser, model) = await OpenBrowserAsync(driver, repo, commits: 2);
            var filterBox = browser.FindControl<TextBox>("FilterBox")!;
            WindowDriver.Press(browser, PhysicalKey.P, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => filterBox.IsFocused);
            browser.KeyTextInput("vendor/sub");
            await driver.WaitForAsync(() => model.FilterResults.Count == 1 && !model.IsFilterLoading);
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => !model.IsFilterActive && model.SelectedRow?.Path == "vendor/sub");

            var selected = Assert.IsType<RepoTreeRow>(model.SelectedRow);
            Assert.True(selected.IsSubmodule);
            Assert.False(selected.IsFolder);
            Assert.False(selected.IsExpanded);
            Assert.True(model.Rows.Cast<RepoTreeRow>().Single(entry => entry.Path == "vendor").IsExpanded);
            Assert.Contains("Submodule", model.ContentsMessage);
        });
    }

    [Fact]
    public async Task Filter_ShowsLoadingMoreAndNoMatchStates_AtMinimumSizeWithLongPaths()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a\n");
        repo.Commit("First");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var longPrefix = "very/long/folder/name/that/does/not/fit/in/the/narrow/tree/column";
        var paths = Enumerable.Range(0, 501).Select(index => $"{longPrefix}/file-{index:D3}.txt").ToArray();
        async IAsyncEnumerable<string> Source([EnumeratorCancellation] CancellationToken token)
        {
            await gate.Task.WaitAsync(token);
            foreach (var path in paths)
            {
                yield return path;
            }
        }

        await app.RunAsync(async driver =>
        {
            await using var browser = await OpenControlledBrowserAsync(
                driver,
                repo,
                resolveTree: (_, _) => Task.FromResult("tree-root"),
                listAllPaths: (_, token) => Source(token));
            var window = browser.Window;
            var model = browser.Model;
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            window.UpdateLayout();
            await driver.WaitForAsync(() => window.ClientSize == new Size(window.MinWidth, window.MinHeight));
            var filterBox = window.FindControl<TextBox>("FilterBox")!;
            var filterList = window.FindControl<ListBox>("FilterList")!;
            WindowDriver.Press(window, PhysicalKey.P, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => filterBox.IsFocused);
            window.KeyTextInput("file-");
            await driver.WaitForAsync(() => model.IsFilterActive && model.IsFilterLoading);
            var loading = window.GetVisualDescendants().OfType<TextBlock>()
                .Single(block => block.IsEffectivelyVisible && block.Text == "Loading the file list...");
            Assert.True(loading.IsEffectivelyVisible);

            gate.SetResult();
            await driver.WaitForAsync(() => model.FilterResults.Count == 500 && !model.IsFilterLoading && model.HasFilterMoreMatches);
            await driver.WaitForAsync(() => filterList.ItemCount == 500);
            var more = window.GetVisualDescendants().OfType<TextBlock>()
                .Single(block => block.IsEffectivelyVisible && block.Text == model.FilterMoreText);
            Assert.Contains("500", more.Text, StringComparison.Ordinal);
            Assert.Contains("501", more.Text, StringComparison.Ordinal);
            Assert.InRange(more.TranslatePoint(default, window)!.Value.X + more.Bounds.Width, 0, window.ClientSize.Width + 0.5);
            Assert.Equal("Filtered files", AutomationProperties.GetName(filterList));
            var first = model.FilterResults[0];
            await driver.WaitForAsync(() => filterList.ContainerFromItem(first) is ListBoxItem);
            var row = filterList.ContainerFromItem(first)!;
            var text = row.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Text == first.DisplayPath);
            Assert.Equal(first.DisplayPath, ToolTip.GetTip(text));
            Assert.Equal(TextTrimming.PrefixCharacterEllipsis, text.TextTrimming);
            Assert.Contains(longPrefix, text.Text, StringComparison.Ordinal);
            Assert.True(row.Bounds.Width > 0 && row.Bounds.Height > 0);

            await driver.WaitForAsync(() => filterList.Scroll is { Extent.Height: > 0 });
            var selected = model.FilterResults.Single(match => match.Path.EndsWith("file-105.txt", StringComparison.Ordinal));
            model.FilterSelectedMatch = selected;
            await driver.WaitForAsync(() => ReferenceEquals(filterList.SelectedItem, selected));
            var scroll = filterList.Scroll!;
            scroll.Offset = new Vector(0, 120);
            window.UpdateLayout();
            await driver.WaitForAsync(() => Math.Abs(scroll.Offset.Y - 120) <= 1);
            filterBox.Text = "file-1";
            await driver.WaitForAsync(() => model.FilterResults.Count == 100 && !model.IsFilterLoading &&
                                          model.FilterResults[0].Path.EndsWith("file-100.txt", StringComparison.Ordinal));
            Assert.Equal(selected.Path, model.FilterSelectedMatch?.Path);
            await driver.WaitForAsync(() => Math.Abs(scroll.Offset.Y - 120) <= 1,
                () => $"filter scroll {scroll.Offset.Y}");

            filterBox.Text = "missing";
            await driver.WaitForAsync(() => model.HasNoFilterMatches && model.FilterResults.Count == 0);
            var noMatch = window.GetVisualDescendants().OfType<TextBlock>()
                .Single(block => block.IsEffectivelyVisible && block.Text == "No files match this filter.");
            Assert.True(noMatch.IsEffectivelyVisible);
        });
    }

    [Fact]
    public async Task Filter_ErrorShowsRetry_AndRetryRecovers()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a\n");
        repo.Commit("First");
        var calls = 0;
        async IAsyncEnumerable<string> Source([EnumeratorCancellation] CancellationToken token)
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                await Task.Yield();
                throw new IOException("controlled failure");
            }

            yield return "src/recovered.txt";
            await Task.CompletedTask;
            token.ThrowIfCancellationRequested();
        }

        await app.RunAsync(async driver =>
        {
            await using var browser = await OpenControlledBrowserAsync(
                driver,
                repo,
                resolveTree: (_, _) => Task.FromResult("tree-root"),
                listAllPaths: (_, token) => Source(token));
            var window = browser.Window;
            var model = browser.Model;
            var filterBox = window.FindControl<TextBox>("FilterBox")!;
            var tree = window.FindControl<ListBox>("TreeList")!;
            WindowDriver.Press(window, PhysicalKey.P, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => filterBox.IsFocused);
            window.KeyTextInput("txt");
            await driver.WaitForAsync(() => model.HasFilterError);
            Assert.Contains("Could not read the file list", model.FilterErrorText);
            var retry = window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Retry"));
            await driver.WaitForAsync(() => retry.IsEffectivelyVisible && retry.IsEffectivelyEnabled);
            var errorText = window.GetVisualDescendants().OfType<TextBlock>()
                .Single(block => block.IsEffectivelyVisible && block.Text == model.FilterErrorText);
            Assert.True(errorText.IsEffectivelyVisible);

            WindowDriver.Press(window, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !model.IsFilterActive && tree.IsEffectivelyVisible && tree.IsKeyboardFocusWithin,
                () => $"active={model.IsFilterActive} visible={tree.IsEffectivelyVisible} focus={tree.IsKeyboardFocusWithin} "
                    + $"focused={window.FocusManager?.GetFocusedElement()?.GetType().Name} text='{filterBox.Text}'");

            WindowDriver.Press(window, PhysicalKey.P, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => filterBox.IsFocused);
            window.KeyTextInput("txt");
            await driver.WaitForAsync(() => model.HasFilterError);
            retry = window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Retry"));
            await driver.WaitForAsync(() => retry.IsEffectivelyVisible && retry.IsEffectivelyEnabled);
            WindowDriver.Click(retry);
            await driver.WaitForAsync(() => !model.IsFilterLoading && !model.HasFilterError && model.FilterResults.Count == 1);
            Assert.Equal("src/recovered.txt", Assert.Single(model.FilterResults).Path);
            Assert.Equal(2, calls);
        });
    }

    private static async Task<(RepoBrowserWindow Browser, RepoBrowserViewModel Model)> OpenBrowserAsync(
        WindowDriver driver, TempRepo repo, int commits)
    {
        await driver.OpenAsync(repo, commits);
        driver.Press(PhysicalKey.E, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
        RepoBrowserWindow? browser = null;
        await driver.WaitForAsync(() => (browser = FindBrowserOrDefault()) is { IsActive: true });
        var model = Assert.IsType<RepoBrowserViewModel>(browser!.DataContext);
        await driver.WaitForAsync(() => model.CommitSha.Length > 0 && model.Rows.Count > 0);
        return (browser, model);
    }

    private static RepoBrowserWindow? FindBrowserOrDefault() =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.Windows.OfType<RepoBrowserWindow>().SingleOrDefault()
            : null;

    private static async Task<ListBoxItem> RowContainerAsync(WindowDriver driver, ListBox list, object item)
    {
        list.ScrollIntoView(item);
        list.UpdateLayout();
        await driver.WaitForAsync(() => list.ContainerFromItem(item) is ListBoxItem);
        return Assert.IsType<ListBoxItem>(list.ContainerFromItem(item));
    }

    private static async Task<ControlledBrowser> OpenControlledBrowserAsync(
        WindowDriver driver,
        TempRepo repo,
        Func<string, CancellationToken, Task<string>>? resolveTree = null,
        Func<string, CancellationToken, IAsyncEnumerable<string>>? listAllPaths = null,
        Func<string, CancellationToken, Task<IReadOnlyList<TreeEntry>>>? list = null,
        Func<string, CancellationToken, Task<string>>? resolve = null,
        IUiDispatcher? ui = null)
    {
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var ops = new RepoTreeOps(repo.Runner);
        var host = new ControlledHost();
        var observed = new List<Task>();
        var dispatcher = new AvaloniaUiDispatcher();
        var syntax = new SyntaxService(dispatcher, HighlightFixture.CreateLoader(_ => { }), _ => { });
        var dependencies = new RepoBrowserDependencies(ui ?? dispatcher, syntax, new DiffDisplayViewModel());
        var model = new RepoBrowserViewModel(
            session, new RepoTreeCache(), host, "harbor", BrowserReference.Named("refs/heads/main"),
            _ => true,
            resolve ?? ((value, token) => ops.ResolveCommitAsync(session.RepoPath, value, token)),
            list ?? ((treeish, token) => ops.ListAsync(session.RepoPath, treeish, token)),
            describeError: (summary, _) => summary,
            observeChild: task =>
            {
                lock (observed)
                {
                    observed.Add(task);
                }
            },
            dependencies: dependencies,
            resolveTree: resolveTree,
            listAllPaths: listAllPaths);
        var window = new RepoBrowserWindow(model, BrowserWindowState.Default, 0, _ => { });
        window.Show();
        window.Activate();
        await driver.WaitForAsync(() => window.IsVisible && window.IsActive);
        await model.InitializeAsync();
        await driver.WaitForAsync(() => model.CommitSha.Length > 0 && model.Rows.Count > 0 && !model.IsContentsLoading);
        return new ControlledBrowser(driver, window, model, host, observed);
    }

    private sealed class HeldTimersDispatcher : IUiDispatcher
    {
        private readonly IUiDispatcher _inner = new AvaloniaUiDispatcher();

        public bool HoldTimers { get; set; }

        public bool CheckAccess() => _inner.CheckAccess();

        public void Post(Action action) => _inner.Post(action);

        public void PostInBackground(Action action) => _inner.PostInBackground(action);

        public Task InvokeAsync(Action action) => _inner.InvokeAsync(action);

        public Task InvokeAsync(Func<Task> action) => _inner.InvokeAsync(action);

        public Task<T> InvokeAsync<T>(Func<T> action) => _inner.InvokeAsync(action);

        // A held tick does not stop the timer, so it ticks again after the release.
        public IUiTimer CreateTimer(TimeSpan interval, Action tick) => _inner.CreateTimer(interval, () =>
        {
            if (!HoldTimers)
            {
                tick();
            }
        });

        public void Observe(Task task, string context) => _inner.Observe(task, context);
    }

    private sealed class ControlledHost : IRepoBrowserHost
    {
        public event Action? RefsChanged;

        public event Action? Closed;

        public bool HasSubscribers => RefsChanged is not null || Closed is not null;
    }

    private sealed class ControlledBrowser(
        WindowDriver driver,
        RepoBrowserWindow window,
        RepoBrowserViewModel model,
        ControlledHost host,
        List<Task> observed) : IAsyncDisposable
    {
        public RepoBrowserWindow Window { get; } = window;

        public RepoBrowserViewModel Model { get; } = model;

        public async ValueTask DisposeAsync()
        {
            if (Window.IsVisible)
            {
                Window.Close();
                await driver.ConfirmCloseAsync(Window);
            }

            await driver.WaitForAsync(() => !Window.IsVisible && !host.HasSubscribers);
            Task[] pending;
            lock (observed)
            {
                pending = [.. observed];
            }

            await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(20));
        }
    }
}
