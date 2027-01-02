using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;

namespace Woodpile.Tests.App;

public sealed class RefreshPartsTests
{
    [Fact]
    public async Task FailedStatus_DoesNotStopTheOtherParts()
    {
        var ran = new List<RepoChangeKind>();
        var broken = new IOException("broken index");

        var (failed, error) = await RefreshParts.RunAsync(RefreshParts.All, part =>
        {
            ran.Add(part);
            return part == RepoChangeKind.Status ? Task.FromException(broken) : Task.CompletedTask;
        });

        Assert.Equal([RepoChangeKind.Status, RepoChangeKind.Worktrees, RepoChangeKind.Refs, RepoChangeKind.Submodules], ran);
        Assert.Equal(RepoChangeKind.Status, failed);
        Assert.Same(broken, error);
    }

    [Fact]
    public async Task OnlyTheAskedParts_Run()
    {
        var ran = new List<RepoChangeKind>();

        var (failed, error) = await RefreshParts.RunAsync(RepoChangeKind.Refs | RepoChangeKind.Status, part =>
        {
            ran.Add(part);
            return Task.CompletedTask;
        });

        Assert.Equal([RepoChangeKind.Status, RepoChangeKind.Refs], ran);
        Assert.Equal(RepoChangeKind.None, failed);
        Assert.Null(error);
    }

    [Fact]
    public Task Cancel_StopsTheRefresh() =>
        Assert.ThrowsAsync<OperationCanceledException>(() =>
            RefreshParts.RunAsync(RefreshParts.All, _ => Task.FromException(new OperationCanceledException())));
}
