using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private const string ExternalToolsPage = "External tools";

    private readonly HashSet<string> _mergeToolFiles = new(StringComparer.Ordinal);

    private async Task OpenExternalDiffForSelectionAsync(RepoTabViewModel tab)
    {
        if (tab.SelectedExternalDiffRequest() is { } request)
        {
            await OpenExternalDiffAsync(tab, request);
        }
    }

    private async Task OpenExternalDiffAsync(RepoTabViewModel tab, ExternalDiffRequest request)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        if (!viewModel.DiffTool.IsConfigured)
        {
            await ShowSettingsDialogAsync(ExternalToolsPage);
            return;
        }

        try
        {
            await new ExternalToolOps(tab.Session.Runner).DiffAsync(tab.RepoPath, viewModel.DiffTool, request);
        }
        catch (Exception exception) when (exception is InvalidOperationException or GitException or IOException)
        {
            viewModel.StatusMessage = exception is InvalidOperationException
                ? exception.Message
                : ViewErrors.Failed("Could not open the external diff tool.", exception);
        }
    }

    private async Task OpenMergeToolAsync(RepoTabViewModel tab, ConflictFileItem item)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        if (!viewModel.MergeTool.IsConfigured)
        {
            await ShowSettingsDialogAsync(ExternalToolsPage);
            return;
        }

        var key = $"{tab.RepoPath}|{item.Path}";
        if (!_mergeToolFiles.Add(key))
        {
            viewModel.StatusMessage = $"The merge tool is already open for {item.Path}.";
            return;
        }

        var shown = tab.ShownOperation;
        MergeToolResult result;
        try
        {
            viewModel.StatusMessage = $"Merge tool is open for {item.Path}.";
            result = await new ExternalToolOps(tab.Session.Runner).MergeAsync(tab.RepoPath, viewModel.MergeTool, item.Path);
        }
        catch (Exception exception) when (exception is InvalidOperationException or GitException or IOException)
        {
            viewModel.StatusMessage = exception is InvalidOperationException
                ? exception.Message
                : ViewErrors.Failed("Could not open the merge tool.", exception);
            return;
        }
        finally
        {
            _mergeToolFiles.Remove(key);
        }

        if (result.CanMarkResolved)
        {
            var error = await RunProgressCommandAsync(
                tab,
                ProgressTitle.For("Resolve conflict"),
                (_, token) => tab.MarkConflictResolvedAsync(item.Path, shown, cancellationToken: token));
            if (string.IsNullOrEmpty(error))
            {
                viewModel.StatusMessage = $"Resolved {item.Path} with the merge tool.";
            }

            return;
        }

        viewModel.StatusMessage = result switch
        {
            { ExitCode: not 0 } => $"The merge tool closed with exit code {result.ExitCode}. {item.Path} is not marked resolved.",
            { HasConflictMarkers: true } => $"{item.Path} still has conflict markers. Press Mark resolved when it is ready.",
            _ => $"The merge tool made no change to {item.Path}.",
        };
        await tab.RefreshStatusAsync();
    }

    private async void OnConflictMergeToolClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is Avalonia.Controls.Button { DataContext: ConflictFileItem item }
                && DataContext is MainWindowViewModel { ActiveTab: { } tab })
            {
                await OpenMergeToolAsync(tab, item);
            }
        }, "Merge tool");
    }
}
