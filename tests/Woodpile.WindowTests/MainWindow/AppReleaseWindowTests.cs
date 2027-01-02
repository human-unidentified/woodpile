using System.Runtime.CompilerServices;
using Avalonia;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AppReleaseWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task EndedApp_IsReleased()
    {
        // Avalonia keeps the first and the last app of a process in static fields, so the test checks one between them.
        await app.RunAsync(_ => Task.CompletedTask);
        var references = await RunAppAsync();
        await app.RunAsync(driver => driver.WaitForReleaseAsync(references));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task<WeakReference[]> RunAppAsync()
    {
        WeakReference[] references = [];
        await app.RunAsync(driver =>
        {
            references =
            [
                new WeakReference(Application.Current),
                new WeakReference(driver.Window),
                new WeakReference(driver.ViewModel),
            ];
            return Task.CompletedTask;
        });
        return references;
    }
}
