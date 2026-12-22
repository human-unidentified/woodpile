using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class DiscardTargetsTests
{
    [Fact]
    public void ForAll_SkipsUntrackedAndAddsBothSidesOfRename()
    {
        var paths = DiscardTargets.ForAll(
        [
            new FileChangeItem("new.txt", "old.txt", 'R', IsStaged: true),
            new FileChangeItem("new.txt", null, 'M', IsStaged: false),
            new FileChangeItem("untracked.txt", null, '?', IsStaged: false),
        ]);

        Assert.Equal(["new.txt", "old.txt"], paths);
    }
}
