using Avalonia.Controls;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>Opens the Browse files windows. One window shows one repository at one ref.</summary>
internal sealed class RepoBrowserWindows
{
    private readonly MainWindowViewModel _settingsOwner;
    private readonly Func<RepoTabViewModel, Task> _optimizeAsync;
    private readonly BrowserWindowRegistry<RepoBrowserWindow> _registry = new();

    public RepoBrowserWindows(MainWindowViewModel settingsOwner, Func<RepoTabViewModel, Task> optimizeAsync)
    {
        _settingsOwner = settingsOwner;
        _optimizeAsync = optimizeAsync;
    }

    public void Open(RepoTabViewModel tab, string? reference = null) =>
        App.FireAndForget(OpenAsync(tab, reference), "Browse files");

    private async Task OpenAsync(RepoTabViewModel tab, string? reference)
    {
        var closed = false;
        void OnClosed() => closed = true;
        tab.Closed += OnClosed;
        BrowserReference identity;
        try
        {
            if (reference is null || reference == "HEAD")
            {
                var head = await tab.Session.ReadHeadAsync();
                if (closed)
                {
                    return;
                }

                identity = BrowserReference.FromHead(head);
            }
            else
            {
                identity = BrowserReference.FromInitialReference(reference);
            }
        }
        finally
        {
            tab.Closed -= OnClosed;
        }

        var repoPath = tab.RepoPath;
        if (_registry.TryGet(repoPath, identity.Value, out var existing))
        {
            Activate(existing);
            return;
        }

        RepoBrowserViewModel? viewModel = null;
        RepoBrowserWindow? window = null;
        window = _registry.Add(repoPath, identity.Value, (cache, index) =>
        {
            viewModel = new RepoBrowserViewModel(
                tab.Session, cache, tab, tab.Title, identity, ViewErrors.Failed,
                task => App.FireAndForget(task, "Browse files refresh"),
                target => _registry.TryRekey(window!, target.Value, out _),
                target =>
                {
                    if (_registry.TryGet(repoPath, target.Value, out var occupied))
                    {
                        Activate(occupied);
                        if (viewModel!.SelectedPath is { } path)
                        {
                            App.FireAndForget(occupied.SelectPathAsync(path, viewModel.SelectedKind, viewModel.DetailMode),
                                "Browse files selection");
                        }
                    }
                },
                _settingsOwner.CreateBrowserDependencies(() => _optimizeAsync(tab)));
            try
            {
                return new RepoBrowserWindow(viewModel, _settingsOwner.BrowserWindow, index, _settingsOwner.SaveBrowserWindow);
            }
            catch
            {
                viewModel.Dispose();
                throw;
            }
        });
        window.Closed += (_, _) => _registry.Remove(window);
        try
        {
            window.Show();
        }
        catch
        {
            _registry.Remove(window);
            viewModel!.Dispose();
            throw;
        }

        App.FireAndForget(viewModel!.InitializeAsync(), "Browse files");
    }

    private static void Activate(RepoBrowserWindow window)
    {
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Activate();
    }

    public void CloseAll()
    {
        foreach (var window in _registry.Snapshot())
        {
            window.Close();
        }
    }
}
