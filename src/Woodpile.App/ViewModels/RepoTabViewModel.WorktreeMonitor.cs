using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    private sealed class WorktreeMonitor : IDisposable
    {
        public WorktreeMonitor(string path, WorktreeWatcher watcher)
        {
            Path = path;
            Watcher = watcher;
        }

        public string Path { get; }

        public WorktreeWatcher Watcher { get; }

        public DateTime LastStatusUtc { get; set; } = DateTime.MinValue;

        public int? LastChangesCount { get; set; }

        public DateTimeOffset? LastActivity { get; set; }

        public StatusPace StatusPace { get; } = new();

        private CancellationTokenSource? _delayCancellation;

        public void SetDelayCancellation(CancellationTokenSource cancellation)
        {
            CancelAndDispose(ref _delayCancellation);
            _delayCancellation = cancellation;
        }

        public void Dispose()
        {
            CancelAndDispose(ref _delayCancellation);
            Watcher.Dispose();
        }
    }
}
