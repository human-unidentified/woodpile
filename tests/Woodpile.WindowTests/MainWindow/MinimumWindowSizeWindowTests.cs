using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Trait("Category", "Integration")]
[Collection(HeadlessAppCollection.Name)]
public sealed class MinimumWindowSizeWindowTests(HeadlessApp app)
{
    [Theory]
    [InlineData(LayoutMode.Bottom)]
    [InlineData(LayoutMode.Right)]
    public async Task FiveConflicts_AtMinimumSize_LeaveTheCommitDetailsVisible(LayoutMode layout)
    {
        using var repo = CreateRepo();
        Assert.Throws<GitException>(() => repo.Run("merge", "side"));

        await app.RunAsync(async driver =>
        {
            await OpenAtMinimumSizeAsync(driver, repo, fontSize: 12, layout);
            await driver.WaitForAsync(() => driver.Tab.HasConflictRows);
            Render(driver.Window);

            var subject = driver.Find<TextBlock>("CommitSubjectText");
            var details = driver.Find<Border>("DetailsBorder");
            var bottom = subject.TranslatePoint(new Point(0, subject.Bounds.Height), details)!.Value.Y;
            Assert.True(bottom <= details.Bounds.Height, $"subject ends at {bottom}, details {details.Bounds.Height}");
            var conflicts = driver.Find<ListBox>("ConflictFilesList");
            Assert.InRange(conflicts.Bounds.Height, 1, 60);
        });
    }

    [Theory]
    [InlineData(LayoutMode.Bottom)]
    [InlineData(LayoutMode.Right)]
    public async Task LargeFont_RaisesTheMinimumHeight_SoHistoryAndTwoFilesShow(LayoutMode layout)
    {
        using var repo = CreateRepo();

        await app.RunAsync(async driver =>
        {
            var window = driver.Window;
            await OpenAtMinimumSizeAsync(driver, repo, fontSize: 16, layout);
            Render(window);

            var screen = window.Screens.Primary!;
            Assert.Equal(Math.Min(747, screen.WorkingArea.Height / screen.Scaling), window.MinHeight);
            Assert.True(FullRows(driver.Find<ListBox>("HistoryList")) >= 1);
            Assert.True(FullRows(driver.Find<ListBox>("CommitFilesList")) >= 2);
        });
    }

    private static TempRepo CreateRepo()
    {
        var repo = new TempRepo();
        WriteFiles("base");
        repo.Commit("base");
        repo.Branch("side");
        WriteFiles("ours");
        repo.Commit("ours");
        repo.Checkout("side");
        WriteFiles("theirs");
        repo.Commit("theirs");
        repo.Checkout("main");
        return repo;

        void WriteFiles(string content)
        {
            for (var number = 1; number <= 5; number++)
            {
                repo.WriteFile($"file{number}.txt", content + "\n");
            }
        }
    }

    private static async Task OpenAtMinimumSizeAsync(WindowDriver driver, TempRepo repo, int fontSize, LayoutMode layout)
    {
        var window = driver.Window;
        var model = driver.ViewModel;
        var settings = model.CreateSettingsDialogResult(null);
        model.ApplySettingsDialogResult(settings with { UiFont = settings.UiFont with { Size = fontSize } }, null);
        ApplyLiveSettings(window, model);
        model.SetLayout(layout);
        ApplyLayout(window, layout);
        await driver.OpenAsync(repo, commits: 2);
        // OpenAsync does not wait for the files of the selected commit. Git reads them after the history.
        await driver.WaitForAsync(() => driver.Find<ListBox>("CommitFilesList").ItemCount == 5);
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        await driver.WaitForAsync(() => window.ClientSize.Height == window.MinHeight, () => $"{window.ClientSize}");
    }

    private static void Render(Window window)
    {
        for (var pass = 0; pass < 4; pass++)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static int FullRows(ListBox list) =>
        list.GetRealizedContainers().Count(row =>
            row.TranslatePoint(default, list) is { } top
            && top.Y >= -0.5
            && top.Y + row.Bounds.Height <= list.Bounds.Height + 0.5);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "ApplyLiveSettings")]
    internal static extern void ApplyLiveSettings(MainWindow window, MainWindowViewModel viewModel);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "ApplyLayout")]
    private static extern void ApplyLayout(MainWindow window, LayoutMode layout);
}
