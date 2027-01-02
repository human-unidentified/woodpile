using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Woodpile.App.Views;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class OperationBannerWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task Conflict_ShowsTheFileAndAbortAsksFirst()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base\n");
        repo.Commit("base");
        repo.Branch("side");
        repo.WriteFile("file.txt", "ours\n");
        repo.Commit("ours");
        repo.Checkout("side");
        repo.WriteFile("file.txt", "theirs\n");
        repo.Commit("theirs");
        repo.Checkout("main");
        Assert.Throws<GitException>(() => repo.Run("merge", "side"));

        await app.RunAsync(async driver =>
        {
            await driver.ViewModel.OpenRepositoryAsync(repo.RepoPath);
            await driver.WaitForAsync(() => driver.Tab.HasConflictRows && driver.Tab.CanAbortOperation);
            var files = driver.Find<ListBox>("ConflictFilesList");
            await driver.WaitForAsync(() => files.GetVisualDescendants().OfType<TextBlock>()
                .Any(text => text.Text == "file.txt" && text.IsEffectivelyVisible));
            Button? abort = null;
            await driver.WaitForAsync(() => (abort = driver.Window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(button => Equals(button.Content, driver.Tab.AbortOperationText)))
                is { IsEffectivelyEnabled: true, Bounds.Width: > 0 });

            WindowDriver.Click(abort!);

            var question = await driver.WaitForDialogAsync<ConfirmDialog>();
            WindowDriver.Press(question, PhysicalKey.Escape);
            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);
            Assert.True(driver.Tab.HasConflictRows);
            await driver.WaitForIdleAsync();
        });
    }
}
