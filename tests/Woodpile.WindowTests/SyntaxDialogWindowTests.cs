using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.Highlighting.TextMate;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.Tests.App.Fakes;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

/// <summary>The diff window of a stash, a compare and a blame change.</summary>
[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class SyntaxDialogWindowTests(HeadlessApp app)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClosedOrHiddenWindow_CancelsTheParse(bool close)
    {
        await app.RunAsync(async driver =>
        {
            var ui = new InlineUiDispatcher();
            var loader = new EndlessLoader();
            var service = new SyntaxService(ui, loader, _ => { });
            var lines = service.Attach(
                new SyntaxRepository("repo", Runner: null!),
                [new DiffLine(DiffLineKind.Added, null, 1, "int value;")],
                [SyntaxFileSource.Untracked("repo", "a.cs")]);
            var syntax = ((SyntaxDiffLines)lines).Syntax;
            var dialog = new DiffPreviewDialog("Stash diff", "stash@{0}", lines);
            dialog.Show(driver.Window);
            var view = dialog.GetVisualDescendants().OfType<DiffViewControl>().Single();
            await driver.WaitForAsync(() => ui.Timers.Count == 1 && ui.Timers[0].IsEnabled);
            ui.Timers[0].Tick();
            await driver.WaitForAsync(() => loader.Started);

            if (close)
            {
                dialog.Close();
            }
            else
            {
                dialog.Hide();
            }

            await driver.WaitForAsync(() => loader.Cancelled);
            Assert.True(service.IsIdle);
            // A closed window also lets the colors go. A hidden one keeps them for the next show.
            Assert.Equal(!close, syntax.HasViewer);
            Assert.Equal(close, view.Lines is null);
            await ui.WaitForObservedAsync();
            dialog.Close();
        });
    }

    private sealed class EndlessLoader : ISyntaxLoader
    {
        private volatile bool _started;
        private volatile bool _cancelled;

        public int MaxFileBytes { get; set; } = 1024;

        public void ClearCache()
        {
        }

        public SyntaxColorScheme Scheme { get; } = new(new TextMateThemes(_ => { }));

        public bool Started => _started;

        public bool Cancelled => _cancelled;

        public async Task<SyntaxFileColors> LoadAsync(
            SyntaxRepository repository,
            SyntaxFileSource source,
            int oldLines,
            int newLines,
            Action? onLargeFile = null,
            CancellationToken cancellationToken = default)
        {
            await using var registration = cancellationToken.Register(() => _cancelled = true);
            _started = true;
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new SyntaxFileColors(null, null);
        }
    }
}
