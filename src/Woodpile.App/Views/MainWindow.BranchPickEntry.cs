namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private sealed record BranchPickEntry(string Display, Func<Task> Action);
}
