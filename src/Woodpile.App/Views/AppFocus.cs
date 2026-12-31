using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>Tells the view model when no window of the app has the focus, and when the main window is minimized.</summary>
internal static class AppFocus
{
    public static void Watch(MainWindow mainWindow, MainWindowViewModel viewModel)
    {
        var state = Window.WindowStateProperty.Changed.AddClassHandler<MainWindow>((window, _) =>
            viewModel.IsMinimized = window.WindowState == WindowState.Minimized);
        var active = WindowBase.IsActiveProperty.Changed.AddClassHandler<Window>((_, _) =>
        {
            if (HasActiveWindow())
            {
                viewModel.IsInBackground = false;
                return;
            }

            // Between two windows of the app, for a moment none is active.
            Dispatcher.UIThread.Post(() => viewModel.IsInBackground = !HasActiveWindow(), DispatcherPriority.Background);
        });
        // A class handler lives as long as the process.
        mainWindow.Closed += (_, _) =>
        {
            state.Dispose();
            active.Dispose();
        };
    }

    private static bool HasActiveWindow() =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
        && desktop.Windows.Any(window => window.IsActive);
}
