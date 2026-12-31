using Woodpile.Git.Model;
using Woodpile.Git.Running;

namespace Woodpile.WindowTests.Fixtures;

internal sealed class HistoryDiffGate
{
    private readonly object _lock = new();
    private HeldCall? _next;

    public int Calls { get; private set; }

    public HeldCall HoldNext()
    {
        lock (_lock)
        {
            var call = new HeldCall();
            _next = call;
            return call;
        }
    }

    public Task<BoundedDiffResult> Commit(
        string sha,
        string? _1,
        string? _2,
        DiffWhitespace _3,
        PatchReadBudget _4,
        CancellationToken _5) =>
        NextOrResult(sha);

    public Task<BoundedDiffResult> Compare(
        string _1,
        string toSha,
        string? _2,
        string? _3,
        DiffWhitespace _4,
        PatchReadBudget _5,
        CancellationToken _6) =>
        NextOrResult(toSha);

    public static BoundedDiffResult Result(string text) =>
        new(
            BoundedDiffStatus.Complete,
            [
                new DiffFile(
                    "a.txt",
                    "a.txt",
                    false,
                    false,
                    false,
                    false,
                    [
                        new DiffHunk(
                            "@@ -1 +1 @@",
                            [new DiffLine(DiffLineKind.Added, null, 1, text)]),
                    ]),
            ]);

    private Task<BoundedDiffResult> NextOrResult(string sha)
    {
        HeldCall? held;
        lock (_lock)
        {
            Calls++;
            held = _next;
            _next = null;
        }

        if (held is null)
        {
            return Task.FromResult(Result("content " + sha));
        }

        held.Started.TrySetResult();
        return held.Completion.Task;
    }

    internal sealed class HeldCall
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<BoundedDiffResult> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release(BoundedDiffResult result) => Completion.TrySetResult(result);

        public void Release(string text) => Release(Result(text));
    }
}
