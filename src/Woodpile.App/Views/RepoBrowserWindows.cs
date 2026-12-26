using Avalonia.Controls;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>Opens the Browse files windows. One window shows one repository at one ref.</summary>
internal sealed class RepoBrowserWindows
{
    private readonly MainWindowViewModel _settingsOwner;
    private readonly BrowserWindowRegistry<RepoBrowserWindow> _registry = new();

    public RepoBrowserWindows(MainWindowViewModel settingsOwner)
    {
        _settingsOwner = settingsOwner;
    }

    public void Open(RepoTabViewModel tab, string? reference = null)
    {
        reference ??= tab.BrowserReference;
        var repoPath = tab.RepoPath;
        if (_registry.TryGet(repoPath, reference, out var existing))
        {
            if (existing.WindowState == WindowState.Minimized)
            {
                existing.WindowState = WindowState.Normal;
            }

            existing.Activate();
            return;
        }

        RepoBrowserViewModel? viewModel = null;
        var window = _registry.Add(repoPath, reference, (cache, index) =>
        {
            viewModel = new RepoBrowserViewModel(
                tab.Session, cache, tab, tab.Title, reference, ViewErrors.Failed, task => App.FireAndForget(task, "Browse files refresh"));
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
        window.Closed += (_, _) => _registry.Remove(repoPath, reference);
        window.Show();
        App.FireAndForget(viewModel!.InitializeAsync(), "Browse files");
    }

    public void CloseAll()
    {
        foreach (var window in _registry.Snapshot())
        {
            window.Close();
        }
    }
}
