using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Trait("Category", "Integration")]
[Collection(HeadlessAppCollection.Name)]
public sealed class HistoryScopeLabelWindowTests(HeadlessApp app)
{
    [Theory]
    [InlineData(12)]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    public async Task ScopeSwitch_IsShortenedInANarrowPane_AndNothingIsClipped(int fontSize)
    {
        using var repo = HistoryRepo.Create(3);
        await app.RunAsync(async driver =>
        {
            var window = driver.Window;
            var model = driver.ViewModel;
            var settings = model.CreateSettingsDialogResult(null);
            model.ApplySettingsDialogResult(settings with { UiFont = settings.UiFont with { Size = fontSize } }, null);
            ApplyLiveSettings(window, model);
            model.SetLayout(LayoutMode.Right);
            ApplyLayout(window, LayoutMode.Right);
            await driver.OpenAsync(repo, commits: 3);
            var history = driver.Find<Grid>("HistoryGrid");
            var columns = driver.Find<Grid>("MainContentGrid").ColumnDefinitions;
            var row = history.GetVisualDescendants().OfType<ShortLabelRow>().Single();
            var labels = row.GetVisualDescendants().OfType<ShortLabel>().ToList();

            // 0 is the smallest window that is allowed.
            foreach (var (width, historyWidth) in new[] { (1900, 1200), (1900, 360), (0, 360), (1900, 1200) })
            {
                window.Width = width == 0 ? window.MinWidth : width;
                await driver.WaitForAsync(() => window.ClientSize.Width == window.Width, () => $"{window.ClientSize}");
                columns[0].Width = new GridLength(historyWidth);
                columns[2].Width = new GridLength(1, GridUnitType.Star);
                Render(window);

                var expected = width == 0 ? null : historyWidth == 360 ? "Current|All" : fontSize <= 24 ? "Current branch|All branches" : null;
                var shown = string.Join('|', labels.Select(label => label.Text));
                if (expected is not null)
                {
                    Assert.Equal(expected, shown);
                }

                foreach (var button in history.GetVisualDescendants().OfType<ToggleButton>())
                {
                    var right = button.TranslatePoint(new Point(button.Bounds.Width, 0), history)!.Value.X;
                    Assert.True(right <= history.Bounds.Width, $"{width}: a button ends at {right} of {history.Bounds.Width}, {shown}");
                    var text = button.GetVisualDescendants().OfType<TextBlock>().Single();
                    Assert.True(text.Bounds.Width >= text.DesiredSize.Width - text.Margin.Left - text.Margin.Right - 0.5);
                }
            }

            var buttons = row.GetVisualDescendants().OfType<ToggleButton>();
            Assert.Equal(["Current branch", "All branches"], buttons.Select(AutomationProperties.GetName));
        });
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

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "ApplyLiveSettings")]
    private static extern void ApplyLiveSettings(MainWindow window, MainWindowViewModel viewModel);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "ApplyLayout")]
    private static extern void ApplyLayout(MainWindow window, LayoutMode layout);
}
