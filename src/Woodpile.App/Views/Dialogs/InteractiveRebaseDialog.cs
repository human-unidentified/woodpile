using Avalonia.Controls;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed class InteractiveRebaseDialog : DialogBase
{
    private const string DialogTitle = "Interactive rebase";

    private readonly InteractiveRebaseViewModel _viewModel;
    private readonly InteractiveRebaseView _view;
    private readonly Button _rebaseButton;
    private bool _canClose;

    public InteractiveRebaseDialog(InteractiveRebaseViewModel viewModel)
        : base(DialogTitle, new DialogSizing(1000, 700, 760, 560, DialogResize.Both))
    {
        _viewModel = viewModel;
        _view = new InteractiveRebaseView { DataContext = viewModel };
        SetContext("Change the commits of", viewModel.BranchName);
        SetBody(_view);

        AddCancelButton("Cancel", Close);
        // Not the default button, so Enter in the list cannot start the rebase.
        _rebaseButton = AddPrimaryButton("Rebase", Apply, isDefault: false);
        ToolTip.SetShowOnDisabled(_rebaseButton, true);
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        UpdateFooter();
        Closing += OnClosing;
        Closed += OnClosed;
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        _view.FocusSelected();
    }

    private void OnViewModelPropertyChanged(object? _, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InteractiveRebaseViewModel.Summary))
        {
            UpdateFooter();
        }
    }

    private void UpdateFooter()
    {
        var error = _viewModel.Error;
        SetFooterText(error ?? _viewModel.Summary, isError: error is not null);
        _rebaseButton.IsEnabled = _viewModel.CanApply;
        ToolTip.SetTip(_rebaseButton, error ?? (_viewModel.HasChanges ? null : "Change the list first."));
    }

    private async void Apply() => await UiErrorBoundary.RunUiAsync(this, async () =>
    {
        if (!_viewModel.CanApply)
        {
            return;
        }

        var deleted = _viewModel.DeletedCommits;
        if (deleted.Count > 0 && !await new ConfirmDialog(
            "Delete commits",
            deleted.Count == 1 ? "Delete 1 commit from the branch?" : $"Delete {deleted.Count} commits from the branch?",
            "The changes leave your files too. To get them back, restore the backup in Actions > Backups.",
            "Rebase",
            dangerous: true,
            deleted).ShowDialog<bool>(this))
        {
            return;
        }

        _canClose = true;
        Close(_viewModel.Plan);
    }, DialogTitle);

    private async void OnClosing(object? _, WindowClosingEventArgs e)
    {
        if (_canClose || !_viewModel.HasChanges || e.CloseReason is not (WindowCloseReason.WindowClosing or WindowCloseReason.Undefined))
        {
            return;
        }

        e.Cancel = true;
        await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            if (await new ConfirmDialog(
                DialogTitle, "Discard the rebase plan?", null, "Discard", dangerous: true).ShowDialog<bool>(this))
            {
                _canClose = true;
                Close(null);
            }
        }, DialogTitle);
    }

    private void OnClosed(object? _, EventArgs _1)
    {
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _view.Detach();
        _view.DataContext = null;
    }
}
