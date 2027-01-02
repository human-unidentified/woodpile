using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;

namespace Woodpile.App.ViewModels;

public sealed partial class HealthViewModel : ViewModelBase
{
    private const string NoGraphStatus = "commit-graph: off";
    private const long SuggestionThresholdMs = 500;

    private readonly RepoSession _session;
    private readonly FileLog? _fileLog;
    private readonly Func<Func<CancellationToken, Task>, CancellationToken, Task<string?>> _executeAndRefresh;
    private bool _checked;

    public HealthViewModel(
        RepoSession session,
        FileLog? fileLog,
        Func<Func<CancellationToken, Task>, CancellationToken, Task<string?>> executeAndRefresh)
    {
        _session = session;
        _fileLog = fileLog;
        _executeAndRefresh = executeAndRefresh;
    }

    private string RepoPath => _session.RepoPath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFsmonitorStatus))]
    private string _fsmonitorStatus = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCommitGraphStatus))]
    private string _commitGraphStatus = string.Empty;

    public IReadOnlyList<string> OptimizeCommands { get; private set; } = [];

    public bool HasFsmonitorStatus => FsmonitorStatus.Length > 0;

    public bool HasCommitGraphStatus => CommitGraphStatus.Length > 0;

    [ObservableProperty]
    private bool _isHealthBannerVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HealthButtonText))]
    private bool _isHealthSuggestion;

    public string HealthButtonText => IsHealthSuggestion ? "Git status is slow" : "Git status report";

    [ObservableProperty]
    private string _healthBannerText = string.Empty;

    public bool HealthSuggestionDismissed { get; set; }

    public long HealthStatusDurationMs { get; private set; }

    public string LastHealthReport { get; private set; } = string.Empty;

    public bool LastOptimizationRevertedFsmonitor { get; private set; }

    public Task CheckOnceAsync(long statusDurationMs)
    {
        if (_checked)
        {
            return Task.CompletedTask;
        }

        _checked = true;
        return CheckRepositoryHealthAsync(statusDurationMs);
    }

    private async Task CheckRepositoryHealthAsync(long statusDurationMs)
    {
        try
        {
            var health = await new RepositoryHealthOps(_session.Runner).ReadAsync(RepoPath);
            ApplyHealth(health);
            HealthStatusDurationMs = statusDurationMs;
            var allowFsmonitor = !OperatingSystem.IsLinux();
            var hasMissingOptimization = !health.UntrackedCacheEnabled
                || !health.HasCommitGraph
                || (allowFsmonitor && !health.FsmonitorEnabled);
            if (hasMissingOptimization
                && statusDurationMs > SuggestionThresholdMs
                && !HealthSuggestionDismissed)
            {
                HealthBannerText = $"Git status takes {statusDurationMs:N0} ms in this repository. Select Optimize to make it faster.";
                IsHealthSuggestion = true;
                IsHealthBannerVisible = true;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _fileLog?.Error("app", $"Repository health check: {exception}");
        }
    }

    private void ApplyHealth(RepositoryHealth health)
    {
        FsmonitorStatus = health.FsmonitorEnabled || OperatingSystem.IsLinux() ? string.Empty : "fsmonitor: off";
        CommitGraphStatus = !health.HasCommitGraph
            ? NoGraphStatus
            : health.HasChangedPathFilters ? string.Empty : "commit-graph: no path filters";
        OptimizeCommands = RepositoryHealthOps.PlannedCommands(health, !OperatingSystem.IsLinux());
    }

    public void DismissHealthSuggestion()
    {
        HealthSuggestionDismissed = true;
        IsHealthBannerVisible = false;
        IsHealthSuggestion = false;
    }

    public void CloseHealthBanner()
    {
        IsHealthBannerVisible = false;
        IsHealthSuggestion = false;
    }

    public async Task<string?> OptimizeRepositoryAsync(
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        LastHealthReport = string.Empty;
        LastOptimizationRevertedFsmonitor = false;
        RepositoryHealthOptimizationResult? result = null;
        var error = await _executeAndRefresh(
            async token => result = await new RepositoryHealthOps(_session.Runner).OptimizeAsync(
                RepoPath,
                !OperatingSystem.IsLinux(),
                HealthStatusDurationMs,
                onOutput,
                cancellationToken: token),
            cancellationToken);

        if (result is not null)
        {
            ApplyHealth(result.Health);
            HealthStatusDurationMs = result.StatusAfterMs;
            var report = $"Repository optimized. Git status now takes {result.StatusAfterMs:N0} ms (before: {result.StatusBeforeMs:N0} ms).";
            if (result.FsmonitorReverted)
            {
                LastOptimizationRevertedFsmonitor = true;
                report += $" The file system monitor made git status slower ({result.FsmonitorBeforeMs:N0} ms before, {result.FsmonitorAfterMs:N0} ms after), so it was turned off again.";
            }

            LastHealthReport = report;
            HealthBannerText = report;
            IsHealthSuggestion = false;
            IsHealthBannerVisible = true;
        }

        return error;
    }
}
