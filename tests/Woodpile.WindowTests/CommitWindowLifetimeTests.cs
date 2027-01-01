using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Input;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class CommitWindowLifetimeTests(HeadlessApp app)
{
    [Fact]
    public async Task OpenAndClose20CommitWindows_ReleasesThem()
    {
        using var repo = new TempRepo();
        repo.WriteFile("code.cs", "public sealed class Sample { public int Value = 1; }\n");
        repo.Commit("Base");
        repo.WriteFile("code.cs", "public sealed class Sample { public int Value = 2; }\n");
        repo.Commit("Edit");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var references = new List<WeakReference>();
            for (var i = 0; i < 20; i++)
            {
                references.AddRange(await RunCycleAsync(driver, tab, i % 2));
            }

            await driver.WaitForReleaseAsync(references);
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference[]> RunCycleAsync(WindowDriver driver, RepoTabViewModel tab, int commit)
    {
        var window = await CommitWindowTests.OpenAsync(driver, tab, CommitWindowTests.Row(tab, commit));
        var model = (CommitWindowViewModel)window.DataContext!;
        var references = new[]
        {
            new WeakReference(window),
            new WeakReference(model),
            new WeakReference(model.Details),
            new WeakReference(model.Details.CommitFileRows),
            new WeakReference(model.Details.DiffLines),
            new WeakReference(window.FindControl<ListBox>("FilesList")),
            new WeakReference(window.FindControl<DiffPane>("DiffHost")),
        };
        WindowDriver.Press(window, PhysicalKey.W, WindowDriver.PlatformModifier);
        await driver.WaitForAsync(() => CommitWindowTests.Windows().Count == 0);
        return references;
    }
}
