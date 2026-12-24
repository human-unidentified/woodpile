using Avalonia.Threading;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

internal sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    public bool CheckAccess() => Dispatcher.UIThread.CheckAccess();

    public void Post(Action action) => Dispatcher.UIThread.Post(action);

    public void PostInBackground(Action action) => Dispatcher.UIThread.Post(action, DispatcherPriority.Background);

    public Task InvokeAsync(Action action) => Dispatcher.UIThread.InvokeAsync(action).GetTask();

    public Task InvokeAsync(Func<Task> action) => Dispatcher.UIThread.InvokeAsync(action);

    public Task<T> InvokeAsync<T>(Func<T> action) => Dispatcher.UIThread.InvokeAsync(action).GetTask();

    public IUiTimer CreateTimer(TimeSpan interval, Action tick) => new AvaloniaUiTimer(interval, tick);

    public void Observe(Task task, string context) => App.FireAndForget(task, context);
}
