using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RewriteBackupsDialogWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task Row_PutsAllColumnsOnOneBaseline()
    {
        await app.RunAsync(async driver =>
        {
            var backup = new RewriteBackup(
                "refs/woodpile/backup/discard/20260102-030405",
                new string('a', 40),
                new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
                "main",
                "main: 2 files, woodpile discard backup 20260102-030405",
                BackupKind.Discard);
            var dialog = new RewriteBackupsDialog(new RewriteBackupsDialogRequest(
                [backup], ["main"], null, () => Task.FromResult<string?>(null)));
            var result = dialog.ShowDialog<RewriteBackupsDialogResult?>(driver.Window);
            await driver.WaitForDialogAsync<RewriteBackupsDialog>();
            await driver.WaitForAsync(() => dialog.GetVisualDescendants().OfType<TextBlock>()
                .Any(block => block.Inlines?.OfType<Run>().Any(run => run.Text == backup.ShortSha) == true && block.Bounds.Height > 0));
            var row = dialog.GetVisualDescendants().OfType<ListBoxItem>().Single();
            var baselines = row.GetVisualDescendants().OfType<TextBlock>()
                .Select(block => block.TranslatePoint(default, row)!.Value.Y + block.TextLayout.TextLines[0].Baseline)
                .ToList();

            Assert.Equal(4, baselines.Count);
            Assert.True(baselines.Max() - baselines.Min() <= 1, $"baselines: {string.Join(", ", baselines)}");

            dialog.Close();
            await result;
        });
    }
}
