using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Platform.Storage;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class CommitWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task Open_ShowsHeaderFilesAndDiff()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);

            var window = await OpenAsync(driver, tab, Row(tab, 0));

            Assert.Equal("Change the files", window.FindControl<SelectableTextBlock>("SubjectText")!.Text);
            Assert.Equal("Body of the change.", window.FindControl<SelectableTextBlock>("BodyText")!.Text!.Trim());
            Assert.StartsWith($"{Row(tab, 0).ShortSha} Change the files (", window.Title, StringComparison.Ordinal);
            Assert.NotEmpty(window.FindControl<ItemsControl>("LabelsList")!.GetVisualDescendants()
                .OfType<TextBlock>());
            var files = window.FindControl<ListBox>("FilesList")!;
            Assert.Equal(3, files.ItemCount);
            Assert.NotEmpty(window.FindControl<DiffPane>("DiffHost")!.Lines!);
        });
    }

    [Fact]
    public async Task FilesList_KeysAndChevron_OpenAndCloseAFolder()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var window = await OpenAsync(driver, tab, Row(tab, 0));
            var files = window.FindControl<ListBox>("FilesList")!;
            var folder = files.Items.OfType<FileFolderRow>().Single();

            WindowDriver.Click(Container(files, folder));
            WindowDriver.Press(window, PhysicalKey.ArrowLeft);
            await driver.WaitForAsync(() => files.ItemCount == 2, () => $"{files.ItemCount} rows");

            var chevron = Container(files, files.Items.OfType<FileFolderRow>().Single())
                .GetVisualDescendants().OfType<TreeChevron>().Single();
            WindowDriver.Click(chevron);
            await driver.WaitForAsync(() => files.ItemCount == 3, () => $"{files.ItemCount} rows");
        });
    }

    [Fact]
    public async Task Open_SameCommitTwice_ActivatesTheWindow()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var window = await OpenAsync(driver, tab, Row(tab, 0));
            driver.Window.Activate();
            await driver.WaitForAsync(() => driver.Window.IsActive);

            Opener(driver).Open(tab, Row(tab, 0));

            await driver.WaitForAsync(() => window.IsActive);
            Assert.Same(window, Assert.Single(Windows()));
        });
    }

    [Fact]
    public async Task Open_TwoCommits_ShowsTwoWindows()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            await OpenAsync(driver, tab, Row(tab, 0));

            Opener(driver).Open(tab, Row(tab, 1));

            await driver.WaitForAsync(() => Windows().Count == 2);
        });
    }

    [Fact]
    public async Task CtrlW_ClosesWithoutAQuestion()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var window = await OpenAsync(driver, tab, Row(tab, 0));

            WindowDriver.Press(window, PhysicalKey.W, WindowDriver.PlatformModifier);

            await driver.WaitForAsync(() => !window.IsVisible && Windows().Count == 0);
        });
    }

    [Fact]
    public async Task Escape_KeepsTheWindowOpen()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var window = await OpenAsync(driver, tab, Row(tab, 0));
            var files = window.FindControl<ListBox>("FilesList")!;
            WindowDriver.Click(Container(files, files.Items[1]!));

            WindowDriver.Press(window, PhysicalKey.Escape);
            await driver.WaitForIdleAsync();

            Assert.True(window.IsVisible);
        });
    }

    [Fact]
    public async Task CloseTab_ClosesItsWindows()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var first = await OpenAsync(driver, tab, Row(tab, 0));
            var second = await OpenAsync(driver, tab, Row(tab, 1));

            driver.ViewModel.CloseTab(tab);

            await driver.WaitForAsync(() => !first.IsVisible && !second.IsVisible && Windows().Count == 0);
        });
    }

    [Fact]
    public async Task CloseMainWindow_ClosesAllAndSavesTheSize()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var window = await OpenAsync(driver, tab, Row(tab, 0));
            window.Width = 900;
            window.Height = 600;
            await driver.WaitForAsync(() => window.ClientSize == new Size(900, 600), () => $"{window.ClientSize}");

            await driver.CloseMainWindowAsync();

            await driver.WaitForAsync(() => !window.IsVisible);
            var saved = new SettingsStore(Path.Combine(HeadlessApp.ProfileFolder, "settings.json")).Load();
            Assert.Equal(900, saved.CommitWindow.Width);
            Assert.Equal(600, saved.CommitWindow.Height);
        });
    }

    [Fact]
    public async Task ThemeAndFontChange_UpdateTheOpenWindow()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var window = await OpenAsync(driver, tab, Row(tab, 0));
            var subject = window.FindControl<SelectableTextBlock>("SubjectText")!;
            var theme = Application.Current!.RequestedThemeVariant;
            var fontSize = subject.FontSize;
            try
            {
                Application.Current.RequestedThemeVariant = ThemeVariant.Light;
                var light = ColorOf(window.Background);
                Application.Current.RequestedThemeVariant = ThemeVariant.Dark;
                Assert.NotEqual(light, ColorOf(window.Background));

                var model = driver.ViewModel;
                var settings = model.CreateSettingsDialogResult(null);
                model.ApplySettingsDialogResult(
                    settings with { UiFont = settings.UiFont with { Size = settings.UiFont.Size + 3 } }, null);
                MinimumWindowSizeWindowTests.ApplyLiveSettings(driver.Window, model);

                await driver.WaitForAsync(() => subject.FontSize > fontSize, () => $"{subject.FontSize}");
            }
            finally
            {
                Application.Current.RequestedThemeVariant = theme;
            }
        });
    }

    [Fact]
    public async Task MinimumSize_ClipsNothing()
    {
        using var repo = CreateRepo();
        var subject = string.Join(' ', Enumerable.Repeat("A long subject of a commit", 12));
        repo.WriteFile("note.txt", "three\n");
        repo.Commit(subject + "\n\n" + string.Join('\n', Enumerable.Repeat("A line of a long body.", 40)));
        for (var i = 0; i < 20; i++)
        {
            repo.Branch($"feature/a-long-branch-name-{i:00}");
        }

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 3);
            var window = await OpenAsync(driver, tab, Row(tab, 0));

            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            await driver.WaitForAsync(() => window.ClientSize == new Size(window.MinWidth, window.MinHeight),
                () => $"{window.ClientSize}");
            window.UpdateLayout();

            foreach (var name in new[] { "SubjectText", "ShowInHistoryButton", "CopyShaButton", "FilesList", "DiffHost" })
            {
                var control = window.FindControl<Control>(name)!;
                var origin = control.TranslatePoint(default, window)!.Value;
                Assert.True(
                    control.Bounds.Width > 0 && control.Bounds.Height > 0
                    && origin.X >= 0 && origin.Y >= 0
                    && origin.X + control.Bounds.Width <= window.ClientSize.Width + 0.5
                    && origin.Y + control.Bounds.Height <= window.ClientSize.Height + 0.5,
                    $"{name} at {origin}, size {control.Bounds.Size}");
            }

            // The header must leave room for the files and the diff.
            Assert.True(window.FindControl<ListBox>("FilesList")!.Bounds.Height >= 150);
        });
    }

    internal static CommitWindows Opener(WindowDriver driver) => driver.Window.CommitWindows(driver.ViewModel);

    internal static IReadOnlyList<CommitWindow> Windows() =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.Windows.OfType<CommitWindow>().ToList()
            : [];

    internal static HistoryRow Row(RepoTabViewModel tab, int index) => (HistoryRow)tab.HistoryItems![index]!;

    internal static async Task<CommitWindow> OpenAsync(WindowDriver driver, RepoTabViewModel tab, HistoryRow commit)
    {
        Opener(driver).Open(tab, commit);
        CommitWindow? window = null;
        await driver.WaitForAsync(() =>
            (window = Windows().SingleOrDefault(candidate =>
                candidate.DataContext is CommitWindowViewModel model && model.Commit.Sha == commit.Sha)) is { IsActive: true }
            && window.DataContext is CommitWindowViewModel { Details: { IsCommitFilesStale: false, DiffLines.Count: > 0 } });
        return window!;
    }

    private static ListBoxItem Container(ListBox list, object item)
    {
        list.ScrollIntoView(item);
        list.UpdateLayout();
        return Assert.IsType<ListBoxItem>(list.ContainerFromItem(item));
    }

    private static Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    private static TempRepo CreateRepo()
    {
        var repo = new TempRepo();
        repo.WriteFile("note.txt", "one\n");
        repo.WriteFile(Path.Combine("folder", "inner.txt"), "one\n");
        repo.Commit("Base");
        repo.WriteFile("note.txt", "two\n");
        repo.WriteFile(Path.Combine("folder", "inner.txt"), "two\n");
        repo.Commit("Change the files\n\nBody of the change.");
        return repo;
    }
}
