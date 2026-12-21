namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private sealed record WorktreeStep(string Label, Func<CancellationToken, Task> Execute, bool Optional);
}
