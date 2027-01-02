using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AskPassNameWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task Question_NamesTheRepository()
    {
        var folder = Path.Combine(Path.GetTempPath(), "woodpile-no-such-folder");
        await app.RunAsync(async driver =>
        {
            driver.ViewModel.SetRepositoryDisplayName(folder, "Orders API");
            using var cancel = new CancellationTokenSource();

            var answer = AskPassDialogs.ShowAsync(driver.Window, AskPassQuestion.Parse(folder, "Password: "), cancel.Token);
            var dialog = await driver.WaitForDialogAsync<AskPassDialog>();

            Assert.Equal("Sign in: Orders API", dialog.Title);
            cancel.Cancel();
            Assert.Null(await answer);
        });
    }
}
