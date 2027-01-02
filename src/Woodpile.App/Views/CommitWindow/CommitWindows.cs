using Avalonia.Controls;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>Opens the commit windows. One window shows one commit of one repository.</summary>
internal sealed class CommitWindows(MainWindowViewModel main, MainWindow host)
{
    private readonly BrowserWindowRegistry<CommitWindow> _registry = new();

    public void Open(RepoTabViewModel tab, HistoryRow commit)
    {
        if (tab.IsClosed)
        {
            return;
        }

        if (_registry.TryGet(tab.RepoPath, commit.Sha, out var existing))
        {
            if (existing.WindowState == WindowState.Minimized)
            {
                existing.WindowState = WindowState.Normal;
            }

            existing.Activate();
            return;
        }

        CommitWindowViewModel? viewModel = null;
        var window = _registry.Add(tab.RepoPath, commit.Sha, (_, index) =>
        {
            viewModel = main.CreateCommitWindowViewModel(tab, commit);
            try
            {
                return new CommitWindow(viewModel, host, main.CommitWindow, index, main.SaveCommitWindow);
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

        App.FireAndForget(viewModel!.LoadAsync(), "Commit window");
    }

    public void CloseAll()
    {
        foreach (var window in _registry.Snapshot())
        {
            window.Close();
        }
    }
}
