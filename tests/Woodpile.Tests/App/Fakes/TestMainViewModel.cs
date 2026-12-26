using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.App.Views;
using Woodpile.Platform.Shell;
using Woodpile.Platform.Storage;

namespace Woodpile.Tests.App.Fakes;

internal static class TestMainViewModel
{
    public static MainWindowViewModel Create(SettingsStore store, InlineUiDispatcher ui, IDialogs dialogs)
    {
        var viewModel = new MainWindowViewModel(
            store,
            fileLog: null,
            new PlatformShell(),
            ui,
            dialogs,
            cacheDirectory: Path.Combine(Path.GetDirectoryName(store.SettingsPath)!, "cache"),
            toHexColor: ColorText.ToHex);
        viewModel.LoadPreferences();
        return viewModel;
    }
}
