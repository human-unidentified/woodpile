using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    private const string NoGraphStatus = "commit-graph: off";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFsmonitorStatus))]
    private string _fsmonitorStatus = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCommitGraphStatus))]
    private string _commitGraphStatus = string.Empty;

    public string CommitGraphStatusTip =>
        CommitGraphStatus == NoGraphStatus
            ? "Git has no commit-graph file in this repository. Select to change it."
            : "The commit-graph has no changed-path filters, so file history and blame are slow. Select to change it.";

    public bool HasFsmonitorStatus => FsmonitorStatus.Length > 0;

    public bool HasCommitGraphStatus => CommitGraphStatus.Length > 0;

    [ObservableProperty]
    private bool _isHealthBannerVisible;

    [ObservableProperty]
    private bool _isHealthSuggestion;

    [ObservableProperty]
    private string _healthBannerText = string.Empty;

    public bool HealthSuggestionDismissed { get; set; }

    public long HealthStatusDurationMs { get; private set; }

    public string LastHealthReport { get; private set; } = string.Empty;

    public bool LastOptimizationRevertedFsmonitor { get; private set; }

    private async Task CheckRepositoryHealthAsync(long statusDurationMs)
    {
        try
        {
            var health = await new RepositoryHealthOps(Session.Runner).ReadAsync(RepoPath);
            ApplyHealth(health);
            HealthStatusDurationMs = statusDurationMs;
            var allowFsmonitor = !OperatingSystem.IsLinux();
            var hasMissingOptimization = !health.UntrackedCacheEnabled
                || !health.HasCommitGraph
                || (allowFsmonitor && !health.FsmonitorEnabled);
            if (hasMissingOptimization
                && statusDurationMs > HealthSuggestionThresholdMs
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
            (Avalonia.Application.Current as App)?.LogCritical("Repository health check", exception);
        }
    }

    private void ApplyHealth(RepositoryHealth health)
    {
        FsmonitorStatus = health.FsmonitorEnabled || OperatingSystem.IsLinux() ? string.Empty : "fsmonitor: off";
        CommitGraphStatus = !health.HasCommitGraph
            ? NoGraphStatus
            : health.HasChangedPathFilters ? string.Empty : "commit-graph: no path filters";
        OnPropertyChanged(nameof(CommitGraphStatusTip));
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
        try
        {
            RepositoryHealthOptimizationResult? result = null;
            await Session.RunMutatingAsync(async token =>
            {
                result = await new RepositoryHealthOps(Session.Runner).OptimizeAsync(
                    RepoPath,
                    !OperatingSystem.IsLinux(),
                    HealthStatusDurationMs,
                    onOutput,
                    cancellationToken: token);
                await RefreshInfoAsync(CancellationToken.None);
            }, cancellationToken);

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

            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (GitException exception)
        {
            var error = exception.StandardError.Trim();
            return error.Length > 0 ? error : exception.Message;
        }
        catch (InvalidOperationException exception)
        {
            return exception.Message;
        }
        catch (ArgumentException exception)
        {
            return exception.Message;
        }
    }
}
