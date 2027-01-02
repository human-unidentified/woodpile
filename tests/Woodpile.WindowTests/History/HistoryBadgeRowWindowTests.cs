using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class HistoryBadgeRowWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task CompactRowWithManyBadges_KeepsTheDateAndTheSha()
    {
        using var repo = HistoryRepo.Create(1);
        foreach (var name in new[] { "first", "second", "third" })
        {
            repo.Run("worktree", "add", "--quiet", "-b", $"feature/{name}-long-branch-name", Path.Combine(repo.RepoPath, ".git", name));
        }

        await app.RunAsync(async driver =>
        {
            var window = driver.Window;
            var tab = await driver.OpenAsync(repo, commits: 1);
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            driver.Press(PhysicalKey.Digit2, WindowDriver.PlatformModifier);
            var row = (HistoryRow)tab.HistoryItems![0]!;
            await driver.WaitForAsync(
                () => window.ClientSize.Width == window.MinWidth && driver.Find<ListBox>("HistoryList").Bounds.Width < window.MinWidth);

            await driver.WaitForAsync(() => IsInside(row.ShortSha) && IsInside(row.Date));

            bool IsInside(string text)
            {
                var block = window.GetVisualDescendants().OfType<TextBlock>()
                    .FirstOrDefault(block => block.Text == text && block.IsEffectivelyVisible && block.FindAncestorOfType<ListBoxItem>() is not null);
                return block?.FindAncestorOfType<ListBoxItem>() is { } item
                    && block.Bounds.Width >= block.DesiredSize.Width - block.Margin.Left - block.Margin.Right
                    && block.TranslatePoint(new Point(block.Bounds.Width, 0), item) is { } end
                    && end.X <= item.Bounds.Width;
            }
        });
    }
}
