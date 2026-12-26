using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

/// <summary>Runs the git commands that the user starts, with the progress sheet or quietly.</summary>
// No ConfigureAwait(false) here: the dialogs and the bound properties need the UI thread.
public sealed class OperationRunner(MainWindowViewModel main, IDialogs dialogs, Action<string, Exception> logCritical)
{
    private int _quietStatusVersion;

    /// <summary>True while a close of the window waits for git. No new command starts then.</summary>
    public bool CloseAfterOperations { get; set; }

    /// <summary>The close of the window compares it to keep the window open for a new error.</summary>
    public int QuietFailures { get; private set; }

    /// <summary>Runs a command with the progress sheet of the tab.</summary>
    /// <returns>Null or empty on success, else the reason why the command did not run or failed.</returns>
    public async Task<string?> RunAsync(
        RepoTabViewModel tab,
        string title,
        Func<Action<string>, CancellationToken, Task<string?>> action,
        string? detail = null,
        bool closeOnSuccess = false,
        ProgressKind kind = ProgressKind.Local)
    {
        tab.DialogCommands.ReleaseOwn();
        if (CloseAfterOperations)
        {
            return "Woodpile is closing.";
        }

        var progress = tab.Progress;
        if (progress.IsRunning)
        {
            return "Another operation is already running.";
        }

        progress.ShowOutput = main.ShowFullOutput;
        progress.Begin(title, detail ?? string.Empty, kind);
        string? error = null;
        var failedTitle = FailedProgressTitle(title);
        var cancelled = false;
        try
        {
            error = await action(progress.Append, progress.Cancellation.Token);
        }
        catch (OperationStoppedException exception)
        {
            cancelled = true;
            error = exception.Message;
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
            error = progress.StopRequested && kind != ProgressKind.Network
                ? ProgressStopText.StoppedMessage
                : "Operation cancelled.";
        }
        catch (GitException exception)
        {
            error = UiErrors.Format(exception);
        }
        catch (Exception exception)
        {
            logCritical(title, exception);
            error = exception.Message;
            failedTitle = FailedTitle(failedTitle, exception);
        }
        finally
        {
            if (progress.StopRequested && error is null)
            {
                progress.Append("Stop requested. Git finished the current command.\n");
            }

            progress.Complete(error);
            if (!string.IsNullOrEmpty(error))
            {
                progress.Title = cancelled ? CancelledProgressTitle(title) : failedTitle;
            }
            else if (progress.StopRequested && kind != ProgressKind.Network)
            {
                progress.Detail = ProgressStopText.StoppedAfterStep;
            }
        }

        if (string.IsNullOrEmpty(error) && !progress.StopRequested && (!progress.ShowOutput || closeOnSuccess))
        {
            progress.Dismiss();
        }

        if (progress.StopRequested && kind != ProgressKind.Network)
        {
            await OfferRecoveryAfterStopAsync(tab, kind, cancelled);
        }

        return error;
    }

    /// <summary>Runs a command with the progress sheet. It asks first when the check finds something that the command loses.</summary>
    /// <param name="readQuestion">Reads the question with one item for each loss, or null without any.</param>
    /// <param name="changedError">The error when there is more to lose than the question showed.</param>
    public async Task RunAfterCheckAsync(
        RepoTabViewModel tab,
        string title,
        Func<CancellationToken, Task<ConfirmRequest?>> readQuestion,
        string changedError,
        Func<Action<string>, CancellationToken, Task> action)
    {
        if (await RunOrReadQuestionAsync(confirmed: null) is { } question)
        {
            main.BeginDialog(tab);
            if (await dialogs.ConfirmAsync(question))
            {
                await RunOrReadQuestionAsync(question);
            }
        }

        async Task<ConfirmRequest?> RunOrReadQuestionAsync(ConfirmRequest? confirmed)
        {
            ConfirmRequest? unconfirmed = null;
            await RunAsync(tab, title, (output, token) => tab.ExecuteAndRefreshAsync(
                async queuedToken =>
                {
                    tab.Progress.Detail = "Checking for commits that can be lost";
                    var losses = await readQuestion(queuedToken);
                    if (losses is not null && confirmed is null)
                    {
                        unconfirmed = losses;
                        return;
                    }

                    if (losses?.Items?.Except(confirmed?.Items ?? []).Any() == true)
                    {
                        throw new InvalidOperationException(changedError);
                    }

                    tab.Progress.Detail = string.Empty;
                    await action(output, queuedToken);
                },
                token));
            if (unconfirmed is null || tab.Progress.StopRequested)
            {
                return null;
            }

            tab.Progress.Dismiss();
            return unconfirmed;
        }
    }

    /// <summary>Runs the steps of one command with the progress sheet. The caller checks that no command runs.</summary>
    /// <param name="done">True when the main change exists. A stop or a failed optional step is only a warning then.</param>
    /// <param name="skippedWarning">The warning for a stop after the main change.</param>
    /// <returns>Null or empty on success, else the error or the warnings.</returns>
    public async Task<string?> RunStepsAsync(
        RepoTabViewModel tab,
        string title,
        string detail,
        IReadOnlyList<OperationStep> steps,
        Func<bool> done,
        string skippedWarning)
    {
        var progress = tab.Progress;
        tab.DialogCommands.ReleaseOwn();
        progress.ShowOutput = main.ShowFullOutput;
        progress.Begin(title, detail, ProgressKind.Local);
        var token = progress.Cancellation.Token;
        var warnings = new List<string>();
        string? error = null;
        string? finalError = null;
        try
        {
            for (var i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                if (token.IsCancellationRequested)
                {
                    Cancelled();
                    break;
                }

                progress.SetStep(i + 1, steps.Count, step.Label);
                try
                {
                    await step.Execute(token);
                }
                catch (OperationCanceledException)
                {
                    Cancelled();
                    break;
                }
                catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    var message = UiErrors.Format(exception);
                    if (done() && step.Optional)
                    {
                        warnings.Add($"{step.Label} failed: {message}");
                        progress.Append($"{message}\n");
                        continue;
                    }

                    error = message;
                    break;
                }
            }
        }
        catch (Exception exception)
        {
            logCritical(title, exception);
            error ??= exception.Message;
        }
        finally
        {
            finalError = error;
            if (finalError is null && warnings.Count > 0)
            {
                finalError = string.Join(Environment.NewLine, warnings);
            }

            progress.Complete(finalError);
            if (string.IsNullOrEmpty(finalError) && !progress.ShowOutput)
            {
                progress.Dismiss();
            }
        }

        return finalError;

        void Cancelled()
        {
            if (done())
            {
                warnings.Add(skippedWarning);
            }
            else
            {
                error = "Operation cancelled.";
            }
        }
    }

    /// <summary>Runs a command without the progress sheet. A failure opens an error dialog.</summary>
    public async Task RunQuietAsync(RepoTabViewModel tab, string title, Func<CancellationToken, Task> action)
    {
        tab.DialogCommands.ReleaseOwn();
        if (CloseAfterOperations)
        {
            return;
        }

        var status = $"{title}…";
        var version = ++_quietStatusVersion;
        if (ReferenceEquals(main.ActiveTab, tab))
        {
            main.StatusMessage = status;
        }

        try
        {
            await action(CancellationToken.None);
        }
        catch (OperationCanceledException) when (tab.Queued.IsDropped)
        {
            // The tab or the window closed while the command waited in the queue.
        }
        catch (GitException exception)
        {
            QuietFailures++;
            await RefreshAfterQuietErrorAsync(tab);
            await dialogs.ShowErrorAsync($"{title} failed", UiErrors.Format(exception));
        }
        catch (Exception exception)
        {
            QuietFailures++;
            logCritical(title, exception);
            await RefreshAfterQuietErrorAsync(tab);
            await dialogs.ShowErrorAsync(FailedTitle($"{title} failed", exception), exception.Message);
        }
        finally
        {
            if (version == _quietStatusVersion && main.StatusMessage == status)
            {
                main.StatusMessage = string.Empty;
            }
        }
    }

    /// <summary>Asks, then aborts the operation of the tab.</summary>
    public async Task ConfirmAndAbortAsync(RepoTabViewModel tab)
    {
        var shown = tab.ShownOperation;
        var operation = tab.AbortOperationName;
        // "git rebase --abort" and "--skip" also reset files that the rebase did not touch.
        var loss = operation switch
        {
            "rebase" => "Resolved conflicts and all uncommitted changes in tracked files are lost.",
            "am" => "The patches that are already applied are removed from the branch. All edits in the conflicted files and all staged changes are lost. If you committed since git am stopped, Git only ends the am and changes nothing.",
            _ => "All edits in the conflicted files and all staged changes are lost.",
        };
        var confirm = await dialogs.ConfirmAsync(new ConfirmRequest(
            $"Abort {operation}",
            $"Abort the {operation}?",
            loss,
            $"Abort {operation}",
            Dangerous: true));
        if (!confirm || tab.Progress.IsClosing || !main.Tabs.Contains(tab))
        {
            return;
        }

        await RunAsync(tab, "Abort", (output, token) => tab.AbortOperationAsync(shown, output, token));
    }

    private async Task OfferRecoveryAfterStopAsync(RepoTabViewModel tab, ProgressKind kind, bool stoppedBeforeStart)
    {
        if (CloseAfterOperations || tab.Progress.IsClosing)
        {
            return;
        }

        if (tab.CanAbortOperation)
        {
            await ConfirmAndAbortAsync(tab);
        }
        else if (kind == ProgressKind.Rewrite && !stoppedBeforeStart)
        {
            main.StatusMessage = "Git finished. To undo, restore the backup in Actions > Backups….";
        }
    }

    private static async Task RefreshAfterQuietErrorAsync(RepoTabViewModel tab)
    {
        try
        {
            await tab.RefreshStatusAsync();
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

    private static string FailedTitle(string title, Exception exception) =>
        exception is DiscardException { OnlySkippedFiles: true } ? "Some files were not discarded" : title;

    private static string CancelledProgressTitle(string title)
    {
        var failed = FailedProgressTitle(title);
        return failed.EndsWith(" failed", StringComparison.Ordinal)
            ? failed[..^" failed".Length] + " cancelled"
            : failed;
    }

    private static string FailedProgressTitle(string title) => title switch
    {
        "Pushing" => "Push failed",
        "Pulling" => "Pull failed",
        "Fetching" => "Fetch failed",
        "Committing" => "Commit failed",
        _ => title.EndsWith(" failed", StringComparison.OrdinalIgnoreCase) ? title : $"{title} failed",
    };
}
