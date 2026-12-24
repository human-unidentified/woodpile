using Avalonia.Controls;
using Avalonia.Input;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DeleteNewFileWindowTests(HeadlessApp app)
{
    [Theory]
    [InlineData("new.txt", "Delete file")]
    [InlineData("nested/", "Delete repository")]
    public async Task Question_HasTheFocusOnCancel_AndEnterKeepsTheFile(string row, string title)
    {
        using var repo = HistoryRepo.Create(1);
        if (row == "nested/")
        {
            repo.Run("init", "--quiet", Path.Combine(repo.RepoPath, "nested"));
        }

        var file = Path.Combine(repo.RepoPath, row == "nested/" ? "nested/new.txt" : row);
        File.WriteAllText(file, "new");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);
            driver.Press(PhysicalKey.G, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            var list = driver.Find<ListBox>("UnstagedChangesList");
            await driver.WaitForAsync(() => list.GetRealizedContainers().Count(IsRow) == 1);
            WindowDriver.Click(list.GetRealizedContainers().Single(IsRow));
            driver.Press(PhysicalKey.Delete);

            var dialog = await driver.WaitForDialogAsync<ConfirmDialog>();
            Assert.Equal(title, dialog.Title);
            var focused = dialog.FocusManager!.GetFocusedElement() as Button;
            Assert.Equal("Cancel", focused?.Content);
            Assert.True(focused!.IsDefault);
            WindowDriver.Press(dialog, PhysicalKey.Enter);

            await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);
            await driver.WaitForIdleAsync();
            Assert.Equal("new", File.ReadAllText(file));
        });

        bool IsRow(Control container) => container.DataContext is ChangeFileRow item && item.File.Path == row;
    }
}
