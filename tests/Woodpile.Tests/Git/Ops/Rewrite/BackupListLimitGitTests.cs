using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class BackupListLimitGitTests : IDisposable
{
    private const int Backups = 20;
    private const int Limit = 8;

    private readonly TempRepo _repo = new();
    private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly RewriteOps _operations;
    private int _started;
    private int _active;
    private int _peak;

    public BackupListLimitGitTests()
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("First");
        for (var i = 0; i < Backups; i++)
        {
            _repo.Run("update-ref", $"refs/woodpile/backup/n{i:D2}", "HEAD");
        }

        _operations = new RewriteOps(_repo.Runner)
        {
            BeforeReadListedLabelForTests = async token =>
            {
                Interlocked.Increment(ref _started);
                var active = Interlocked.Increment(ref _active);
                InterlockedMax(ref _peak, active);
                try
                {
                    await _gate.Task.WaitAsync(token);
                }
                finally
                {
                    Interlocked.Decrement(ref _active);
                }
            },
        };
    }

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task ListBackupsAsync_ReadsOnlyAFewLabelsAtOnce()
    {
        var listing = _operations.ListBackupsAsync(_repo.RepoPath, TestContext.Current.CancellationToken);
        await WaitForReadsAsync();

        _gate.SetResult();

        Assert.Equal(Backups, (await listing).Count);
        Assert.Equal(Backups, _started);
        Assert.Equal(Limit, _peak);
    }

    [Fact]
    public async Task ListBackupsAsync_Cancelled_StartsNoMoreReads()
    {
        using var cancellation = new CancellationTokenSource();
        var listing = _operations.ListBackupsAsync(_repo.RepoPath, cancellation.Token);
        await WaitForReadsAsync();

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => listing);
        Assert.Equal(Limit, _started);
    }

    private async Task WaitForReadsAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (Volatile.Read(ref _started) < Limit)
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while (value > (current = Volatile.Read(ref target))
            && Interlocked.CompareExchange(ref target, value, current) != current)
        {
        }
    }
}
