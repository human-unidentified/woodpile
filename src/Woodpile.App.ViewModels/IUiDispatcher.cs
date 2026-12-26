namespace Woodpile.App.ViewModels;

/// <summary>The UI thread, so that tests can run a view model without Avalonia.</summary>
public interface IUiDispatcher
{
    bool CheckAccess();

    void Post(Action action);

    /// <summary>Runs the action after the other work of the UI thread.</summary>
    void PostInBackground(Action action);

    Task InvokeAsync(Action action);

    Task InvokeAsync(Func<Task> action);

    Task<T> InvokeAsync<T>(Func<T> action);

    IUiTimer CreateTimer(TimeSpan interval, Action tick);

    /// <summary>Logs the error of a task that nobody awaits.</summary>
    void Observe(Task task, string context);
}
