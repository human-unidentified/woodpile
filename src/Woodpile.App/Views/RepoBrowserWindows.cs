using Avalonia.Controls;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>Keeps the open Browse files windows. One window shows one repository at one ref.</summary>
internal sealed class RepoBrowserWindows
{
    private static readonly StringComparer KeyComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private readonly MainWindowViewModel _settingsOwner;
    private readonly Dictionary<string, RepoBrowserWindow> _windows = new(KeyComparer);

    public RepoBrowserWindows(MainWindowViewModel settingsOwner)
    {
        _settingsOwner = settingsOwner;
    }

    public void Open(RepoTabViewModel tab, string? reference = null)
    {
        reference ??= tab.BrowserReference;
        var key = $"{tab.RepoPath}\n{reference}";
        if (_windows.TryGetValue(key, out var existing))
        {
            if (existing.WindowState == WindowState.Minimized)
            {
                existing.WindowState = WindowState.Normal;
            }

            existing.Activate();
            return;
        }

        var viewModel = new RepoBrowserViewModel(tab.Session, tab, tab.Title, reference, UiErrors.Failed);
        var window = new RepoBrowserWindow(viewModel, _settingsOwner.BrowserWindow, _windows.Count, _settingsOwner.SaveBrowserWindow);
        _windows[key] = window;
        window.Closed += (_, _) => _windows.Remove(key);
        window.Show();
        App.FireAndForget(viewModel.InitializeAsync(), "Browse files");
    }

    public void CloseAll()
    {
        foreach (var window in _windows.Values.ToList())
        {
            window.Close();
        }
    }
}
