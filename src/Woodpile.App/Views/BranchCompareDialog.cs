using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;

namespace Woodpile.App.Views;

public sealed class BranchCompareDialog : DialogBase
{
    private readonly BranchCompareView _view;
    private readonly BranchCompareViewModel _viewModel;

    public BranchCompareDialog(BranchCompareDialogRequest request)
        : base("Compare branches", new DialogSizing(1024, 700, 720, 440, DialogResize.Both))
    {
        _viewModel = request.ViewModel;
        _view = new BranchCompareView { DataContext = _viewModel };
        _viewModel.CommitActivated += OnCommitActivated;
        SetBody(_view);
        SetInitialFocus(_view.InitialFocusTarget);
        AddCancelButton("Close", () => Close(null), isDefault: true);
        Opened += OnOpened;
        Closed += OnClosed;
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        Opened -= OnOpened;
        _viewModel.Start();
    }

    private void OnCommitActivated(string sha) => Close(sha);

    private void OnClosed(object? sender, EventArgs e)
    {
        Closed -= OnClosed;
        _viewModel.CommitActivated -= OnCommitActivated;
        _view.Detach();
        _viewModel.Dispose();
        _view.DataContext = null;
    }
}
