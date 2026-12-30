using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Woodpile.App.ViewModels;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

/// <summary>The border between the commit header and the Files list can be dragged.</summary>
[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class CommitHeaderSplitterWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task DragChangesAndSavesTheHeight_DoubleClickResetsIt()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var view = await OpenAsync(driver, repo);
            var automatic = view.Height;
            Assert.Equal(0, driver.ViewModel.CommitHeaderHeight);
            Assert.Equal(Math.Floor(view.Details.Bounds.Height * 0.45), automatic);

            view.Drag(-40);
            Assert.Equal(automatic - 40, view.Height);
            Assert.Equal(automatic - 40, SavedHeight());

            driver.Find<ListBox>("HistoryList").SelectedIndex = 1;
            await driver.WaitForAsync(() => driver.Tab.CommitDetails.CommitSubject == "First");
            view.Layout();
            Assert.Equal(automatic - 40, view.Height);

            view.DoubleClick();
            Assert.Equal(automatic, view.Height);
            Assert.Equal(0, SavedHeight());
        });
    }

    [Fact]
    public async Task Drag_StopsAtOneMessageLineAndAtTwoFileRows()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var view = await OpenAsync(driver, repo);

            view.Drag(-2000);
            var body = driver.Find<ScrollViewer>("CommitBodyScrollViewer");
            var line = driver.Find<SelectableTextBlock>("CommitBodyText").LineHeight;
            Assert.Equal(line, body.Bounds.Height);

            view.Drag(2000);
            var list = driver.Find<ListBox>("CommitFilesList");
            var row = list.ContainerFromIndex(0)!.Bounds.Height;
            Assert.InRange(list.Bounds.Height, 2 * row, (2 * row) + 1);
            Assert.True(driver.Find<Grid>("CommitFilesHeader").Bounds.Height > 0);
        });
    }

    [Fact]
    public async Task SmallWindow_ClampsTheShownHeightAndKeepsTheSavedOne()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var view = await OpenAsync(driver, repo);
            view.Drag(2000);
            var saved = view.Height;

            await view.ResizeAsync(driver.Window.MinWidth, driver.Window.MinHeight);
            Assert.True(view.Height < saved, $"{view.Height} >= {saved}");
            Assert.Equal(saved, SavedHeight());

            await view.ResizeAsync(1400, 900);
            view.GrowPane();
            Assert.Equal(saved, view.Height);
        });
    }

    [Fact]
    public async Task SavedHeight_AppliesInEveryLayout()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var view = await OpenAsync(driver, repo);
            view.Drag(-2000);
            view.Drag(30);
            var saved = view.Height;

            driver.Press(PhysicalKey.Digit2, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => driver.ViewModel.Layout == LayoutMode.Right);
            view.Layout();

            // The diff splitter still sizes the file area.
            var rows = driver.Find<Grid>("DetailsInnerGrid").RowDefinitions;
            var diffSplitter = driver.Find<GridSplitter>("FilesDiffSplitter");
            var before = rows[0].ActualHeight;
            view.DragControl(diffSplitter, 150);
            Assert.Equal(before + 150, rows[0].ActualHeight);
            Assert.Equal(saved, view.Height);
            view.Drag(70);
            Assert.Equal(saved + 70, view.Height);
            view.DragControl(diffSplitter, -2000);
            Assert.True(view.Height < saved + 70, $"{view.Height}");
            Assert.Equal(saved + 70, SavedHeight());

            driver.Press(PhysicalKey.Digit3, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => driver.ViewModel.Layout == LayoutMode.Off);
            view.Layout();
            WindowDriver.Click(driver.Find<ListBox>("HistoryList").ContainerFromIndex(0)!, times: 2);
            await driver.WaitForAsync(() => view.Details.IsVisible);
            view.Layout();
            Assert.Equal(saved + 70, view.Height);
            view.DoubleClick();
            Assert.Equal(0, SavedHeight());
        });
    }

    private static TempRepo CreateRepo() =>
        RepoStart.Create("commit-header-splitter", repo =>
        {
            repo.WriteFile("a.txt", "a");
            repo.Commit("First");
            for (var file = 0; file < 8; file++)
            {
                repo.WriteFile($"file{file}.txt", "x");
            }

            repo.Commit("Second");
        });

    private static double SavedHeight()
    {
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(HeadlessApp.ProfileFolder, "settings.json")));
        return settings.RootElement.GetProperty("layout").GetProperty("commitHeaderHeight").GetDouble();
    }

    private static async Task<Header> OpenAsync(WindowDriver driver, TempRepo repo)
    {
        await driver.OpenAsync(repo, commits: 2);
        var view = new Header(driver);
        await view.ResizeAsync(1400, 900);
        view.GrowPane();
        await driver.WaitForAsync(() => driver.Find<ListBox>("CommitFilesList").ContainerFromIndex(0) is not null);
        view.Layout();
        return view;
    }

    private sealed class Header(WindowDriver driver)
    {
        public Border Details => driver.Find<Border>("DetailsBorder");

        public double Height => driver.Find<Border>("CommitHeaderBorder").Bounds.Height;

        public void Layout()
        {
            Dispatcher.UIThread.RunJobs();
            driver.Window.UpdateLayout();
            driver.Window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }

        public async Task ResizeAsync(double width, double height)
        {
            driver.Window.Width = width;
            driver.Window.Height = height;
            await driver.WaitForAsync(() => driver.Window.ClientSize == new Size(width, height), () => $"{driver.Window.ClientSize}");
            Layout();
        }

        // The default pane has no room to make the header taller.
        public void GrowPane() => DragControl(driver.Find<GridSplitter>("HistoryDetailsSplitter"), -250);

        public void Drag(double delta) => DragControl(driver.Find<GridSplitter>("CommitHeaderSplitter"), delta);

        public void DragControl(Control splitter, double delta)
        {
            var window = driver.Window;
            var from = WindowDriver.CenterOf(splitter);
            var to = from + new Point(0, delta);
            window.MouseMove(from);
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            Layout();
            window.MouseUp(to, MouseButton.Left);
            Layout();
        }

        public void DoubleClick()
        {
            WindowDriver.Click(driver.Find<GridSplitter>("CommitHeaderSplitter"), times: 2);
            Layout();
        }
    }
}
