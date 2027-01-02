using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Media;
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
    [InlineData(14)]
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

            foreach (var (width, historyWidth) in new[] { (1900, 1200), (1900, 360), (1900, 1200) })
            {
                window.Width = width;
                await driver.WaitForAsync(() => window.ClientSize.Width == window.Width, () => $"{window.ClientSize}");
                columns[0].Width = new GridLength(historyWidth);
                columns[2].Width = new GridLength(1, GridUnitType.Star);
                Render(window);

                var expected = historyWidth == 360 ? "Current|All" : "Current branch|All branches";
                var shown = string.Join('|', labels.Select(label => label.Text));
                Assert.Equal(expected, shown);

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

    [Fact]
    public async Task ShortLabels_WiderThanTheRow_EndWithAnEllipsis_AndTheFullOnesComeBack()
    {
        await app.RunAsync(async driver =>
        {
            var first = new ShortLabel { FullText = "Current branch", ShortText = "Current", FontSize = 20 };
            var second = new ShortLabel { FullText = "All branches", ShortText = "All", FontSize = 20 };
            var switcher = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Children = { first, second } };
            var row = new ShortLabelRow { Children = { switcher, new Border() }, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            var window = new Window { Width = 600, Height = 200, Content = row };
            window.Show();
            try
            {
                row.Width = 60;
                Render(window);
                var shortWidth = switcher.DesiredSize.Width;
                Assert.Equal("Current|All", $"{first.Text}|{second.Text}");

                row.Width = shortWidth - 20;
                Render(window);
                var right = second.TranslatePoint(new Point(second.Bounds.Width, 0), row)!.Value.X;
                Assert.Equal(TextTrimming.CharacterEllipsis, first.TextTrimming);
                Assert.True(right <= row.Bounds.Width + 0.5, $"the last label ends at {right} of {row.Bounds.Width}");

                row.Width = 500;
                Render(window);
                Assert.Equal("Current branch|All branches", $"{first.Text}|{second.Text}");
                Assert.True(first.TextLayout.TextLines.All(line => !line.HasCollapsed));
            }
            finally
            {
                window.Close();
            }

            await Task.CompletedTask;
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
