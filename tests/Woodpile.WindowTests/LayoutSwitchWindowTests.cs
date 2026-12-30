using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Woodpile.App.ViewModels;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

/// <summary>Switching the layout with Ctrl+1, Ctrl+2 and Ctrl+3 must not change the saved panel sizes.</summary>
[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class LayoutSwitchWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task LayoutSwitchesInACircle_KeepThePanelWidths()
    {
        using var repo = HistoryRepo.Create(60);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 60);
            var window = driver.Window;
            window.Width = 1600;
            window.Height = 900;
            await driver.WaitForAsync(() => window.ClientSize.Width == 1600, () => $"{window.ClientSize}");
            Layout();

            driver.Press(PhysicalKey.Digit1, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => driver.ViewModel.Layout == LayoutMode.Bottom);
            Layout();

            var files = driver.Find<Border>("FilesBorder");
            var details = driver.Find<Grid>("DetailsInnerGrid");
            var history = new HistoryView(driver);
            await history.PageDownAsync(pages: 2);
            Layout();

            var placeBefore = history.Place;
            var filesWidthBefore = driver.ViewModel.FilesWidth;
            var rightDetailsWidthBefore = driver.ViewModel.RightDetailsWidth;
            var columnBefore = details.ColumnDefinitions[0].Width.Value;
            var boundsBefore = files.Bounds.Width;
            Assert.True(
                Math.Abs(columnBefore - filesWidthBefore) < 1 && columnBefore > 250,
                $"The baseline is not the saved width: column {columnBefore}, bounds {boundsBefore}, "
                    + $"saved {filesWidthBefore}, window {window.ClientSize}, layout {driver.ViewModel.Layout}.");

            for (var circle = 0; circle < 2; circle++)
            {
                foreach (var (key, layout) in new[]
                {
                    (PhysicalKey.Digit2, LayoutMode.Right),
                    (PhysicalKey.Digit3, LayoutMode.Off),
                    (PhysicalKey.Digit1, LayoutMode.Bottom),
                })
                {
                    driver.Press(key, WindowDriver.PlatformModifier);
                    await driver.WaitForAsync(() => driver.ViewModel.Layout == layout, () => LayoutModeText.ToSetting(driver.ViewModel.Layout));
                    Layout();
                }
            }

            Layout();
            var columnAfter = details.ColumnDefinitions[0].Width.Value;
            Assert.True(
                Math.Abs(columnAfter - columnBefore) < 1,
                $"The files column changed: {columnBefore} -> {columnAfter}, bounds {files.Bounds.Width}, "
                    + $"saved filesWidth {driver.ViewModel.FilesWidth} (before {filesWidthBefore}).");
            Assert.True(
                Math.Abs(files.Bounds.Width - boundsBefore) < 1,
                $"The files panel changed: {boundsBefore} -> {files.Bounds.Width}.");
            Assert.True(
                Math.Abs(driver.ViewModel.FilesWidth - filesWidthBefore) < 1,
                $"filesWidth changed: {filesWidthBefore} -> {driver.ViewModel.FilesWidth}.");
            Assert.True(
                Math.Abs(driver.ViewModel.RightDetailsWidth - rightDetailsWidthBefore) < 1,
                $"rightDetailsWidth changed: {rightDetailsWidthBefore} -> {driver.ViewModel.RightDetailsWidth}.");
            using var settings = JsonDocument.Parse(
                File.ReadAllText(Path.Combine(HeadlessApp.ProfileFolder, "settings.json")));
            var savedLayout = settings.RootElement.GetProperty("layout");
            Assert.True(
                Math.Abs(savedLayout.GetProperty("filesWidth").GetDouble() - filesWidthBefore) < 1,
                $"settings.json filesWidth changed: {filesWidthBefore} -> {savedLayout.GetProperty("filesWidth")}.");
            Assert.True(
                Math.Abs(savedLayout.GetProperty("rightDetailsWidth").GetDouble() - rightDetailsWidthBefore) < 1,
                $"settings.json rightDetailsWidth changed: {rightDetailsWidthBefore} -> {savedLayout.GetProperty("rightDetailsWidth")}.");

            await driver.WaitForAsync(() => history.Place == placeBefore, () => $"{history.Place}, before: {placeBefore}");

            void Layout()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
        });
    }
}
