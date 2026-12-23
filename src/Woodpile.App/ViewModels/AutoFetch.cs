using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

/// <summary>One fetch in the background. It never asks the user a question.</summary>
internal static class AutoFetch
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(120);

    private static readonly Dictionary<string, string> NoQuestions = new()
    {
        ["GCM_INTERACTIVE"] = "never",
        [AskPass.ModeVariable] = AskPass.DenyMode,
    };

    public static async Task RunAsync(RepoSession session, AutoFetchCoordinator coordinator)
    {
        var state = coordinator.StateOf(session.CommonDir);
        if (state.IsPausedByAuth)
        {
            return;
        }

        using var limit = new CancellationTokenSource(Limit);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
        if (!coordinator.TryBegin(session.CommonDir, cancellation))
        {
            return;
        }

        try
        {
            // False means that the queue is busy. The next tick tries again.
            if (await session.TryRunMutatingAsync(
                token => new RemoteOps(session.Runner).FetchAsync(
                    session.RepoPath,
                    additionalEnvironment: NoQuestions,
                    cancellationToken: token),
                cancellation.Token))
            {
                state.Clear();
            }
        }
        catch (OperationCanceledException)
        {
            // Without the time limit, a command of the user stopped this fetch. That is not an error.
            if (limit.IsCancellationRequested)
            {
                state.Fail(AutoFetchErrorKind.Network, DateTime.Now);
            }
        }
        catch (GitException exception)
        {
            state.Fail(AutoFetchState.FindKind(exception.StandardError), DateTime.Now);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            state.Fail(AutoFetchErrorKind.Other, DateTime.Now);
        }
        finally
        {
            coordinator.End(session.CommonDir);
        }
    }
}
