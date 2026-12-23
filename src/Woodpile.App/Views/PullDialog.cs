using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;

namespace Woodpile.App.Views;

public sealed class PullDialog : DialogBase
{
    private const string FastForwardOnlyMode = "Fast-forward only";
    private const string MergeMode = "Merge";
    private const string RebaseMode = "Rebase";

    public PullDialog(
        IReadOnlyList<RemoteItem> remotes,
        IReadOnlyList<string> remoteBranches,
        string localBranch,
        string upstream,
        string selectedRemote,
        string? selectedRemoteBranch,
        bool commitMerged,
        bool includeMessages,
        bool noFastForward,
        PullStrategy initialStrategy,
        Func<string, Task<IReadOnlyList<string>>> readKnownBranches,
        Func<string, Task<IReadOnlyList<string>>> loadRemoteBranches,
        int? behind = null)
        : base("Pull", DialogSizing.Fixed(600))
    {
        SetContext(
            "Into",
            localBranch,
            behind is > 0 ? $" \u00B7 {behind} {(behind == 1 ? "commit" : "commits")} to pull" : null);

        var remoteNames = remotes.Select(remote => remote.Name).ToList();
        var remoteCombo = new ComboBox
        {
            ItemsSource = remoteNames,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var urlText = Hint(string.Empty);
        urlText.TextWrapping = TextWrapping.NoWrap;
        urlText.TextTrimming = TextTrimming.CharacterEllipsis;

        var branchCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            PlaceholderText = "Choose a branch",
        };
        var refreshButton = new Button
        {
            Content = "\u21BB",
            VerticalAlignment = VerticalAlignment.Center,
        };
        refreshButton.Classes.Add("outline");
        refreshButton.Classes.Add("dlg");
        refreshButton.Classes.Add("icon");
        WithHint(refreshButton, "Reload the branch list from the remote.");
        var branchRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = UiTokens.Space(8),
        };
        branchRow.Children.Add(branchCombo);
        Grid.SetColumn(refreshButton, 1);
        branchRow.Children.Add(refreshButton);

        void UpdateUrl()
        {
            var selected = remoteCombo.SelectedItem as string;
            var url = remotes.FirstOrDefault(remote => remote.Name == selected)?.Url ?? string.Empty;
            urlText.Text = url;
            ToolTip.SetTip(urlText, url.Length > 0 ? url : null);
        }

        remoteCombo.SelectedItem = remoteNames.Contains(selectedRemote, StringComparer.Ordinal)
            ? selectedRemote
            : remoteNames.FirstOrDefault();

        void ShowBranches(IReadOnlyList<string> branches, string? preferred)
        {
            branchCombo.ItemsSource = branches;
            branchCombo.SelectedItem = preferred is null
                ? PullTarget.DefaultBranch(branches, remoteCombo.SelectedItem as string ?? string.Empty, upstream, localBranch)
                : branches.FirstOrDefault(branch => branch == preferred);
        }

        var branchRequests = new LatestRequest();
        remoteCombo.SelectionChanged += async (_, _) => await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            UpdateUrl();
            // The branches of the old remote must not stay: Pull would use them with the new remote.
            branchCombo.ItemsSource = null;
            if (remoteCombo.SelectedItem is string remote
                && await branchRequests.RunAsync(() => readKnownBranches(remote)) is { } known)
            {
                ShowBranches(known, remote == selectedRemote ? selectedRemoteBranch : null);
            }
        }, "Read branches");
        UpdateUrl();
        ShowBranches(remoteBranches, selectedRemoteBranch);
        refreshButton.Click += async (_, _) => await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            var remote = remoteCombo.SelectedItem as string;
            if (string.IsNullOrEmpty(remote))
            {
                return;
            }

            refreshButton.IsEnabled = false;
            try
            {
                if (await branchRequests.RunAsync(() => loadRemoteBranches(remote)) is { } loaded)
                {
                    ShowBranches(loaded, branchCombo.SelectedItem as string);
                }
            }
            catch (Exception) when (branchCombo.ItemsSource is null)
            {
                // The refresh replaced the read of the known branches after a change of the remote.
                if (await branchRequests.RunAsync(() => readKnownBranches(remote)) is { } known)
                {
                    ShowBranches(known, null);
                }

                throw;
            }
            finally
            {
                refreshButton.IsEnabled = true;
            }
        }, "Refresh branches");

        var initialMode = initialStrategy switch
        {
            PullStrategy.Rebase => RebaseMode,
            PullStrategy.Merge => MergeMode,
            _ => FastForwardOnlyMode,
        };
        var mode = initialMode;
        Control? mergeOptionsBox = null;
        var modeHints = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [FastForwardOnlyMode] = "Stops when the branches diverged. Nothing is merged or rewritten (git pull --ff-only).",
            [MergeMode] = "Combines the remote branch into the current branch and creates a merge commit when needed (git pull).",
            [RebaseMode] = "Replays your local commits on top of the remote branch (git pull --rebase). Rewrites local commits that are not pushed yet.",
        };
        var modeHintText = Hint(modeHints[initialMode]);
        var modeControl = Segmented(
            [FastForwardOnlyMode, MergeMode, RebaseMode],
            initialMode,
            selected =>
            {
                mode = selected;
                modeHintText.Text = modeHints[selected];
                if (mergeOptionsBox is not null)
                {
                    mergeOptionsBox.IsVisible = string.Equals(selected, MergeMode, StringComparison.Ordinal);
                }
            },
            modeHints);

        var commitBox = Option(
            "Commit the merge at once",
            "Off = stop before the merge commit (--no-commit).",
            commitMerged,
            "Commits the merge immediately. Turn off to stop before the merge commit (git pull --no-commit).");
        var noFfBox = Option(
            "Always create a merge commit",
            "--no-ff",
            noFastForward,
            "Always creates a merge commit, also when a fast-forward is possible (git pull --no-ff).");
        var messagesBox = Option(
            "Add merged commit subjects to the message",
            "--log",
            includeMessages,
            "Adds the subjects of merged commits to the merge commit message (git pull --log).");

        mergeOptionsBox = Options(commitBox, noFfBox, messagesBox);
        mergeOptionsBox.IsVisible = string.Equals(initialMode, MergeMode, StringComparison.Ordinal);

        var fieldRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("160,*"),
            ColumnSpacing = UiTokens.Space(16),
        };
        fieldRow.Children.Add(Labeled(
            "Remote",
            remoteCombo,
            "Remote repository to pull from (git pull <remote> <branch>)."));
        var branchColumn = Labeled(
            "Branch",
            branchRow,
            "Remote branch to pull from (git pull <remote> <branch>).");
        Grid.SetColumn(branchColumn, 1);
        fieldRow.Children.Add(branchColumn);
        var fields = new StackPanel
        {
            Spacing = UiTokens.Space(8),
            Children = { fieldRow, urlText },
        };
        var modeColumn = Labeled(
            "Mode",
            new StackPanel
            {
                Spacing = UiTokens.Space(8),
                Children = { modeControl, modeHintText },
            },
            "Choose how the remote branch is combined with your local branch.");

        SetBody(new StackPanel
        {
            Spacing = UiTokens.Space(24),
            Children = { fields, modeColumn, mergeOptionsBox },
        });
        AddCancelButton("Cancel", () => Close(null));
        var pullButton = AddPrimaryButton("Pull", () =>
        {
            var remote = remoteCombo.SelectedItem as string ?? string.Empty;
            var branch = branchCombo.SelectedItem as string ?? string.Empty;
            if (string.IsNullOrEmpty(remote) || string.IsNullOrEmpty(branch))
            {
                return;
            }

            Close(new PullDialogResult(
                remote,
                branch,
                commitBox.IsChecked == true,
                messagesBox.IsChecked == true,
                noFfBox.IsChecked == true,
                string.Equals(mode, RebaseMode, StringComparison.Ordinal),
                string.Equals(mode, FastForwardOnlyMode, StringComparison.Ordinal)));
        });
        ToolTip.SetShowOnDisabled(pullButton, true);

        void UpdatePullButton()
        {
            pullButton.IsEnabled = branchCombo.SelectedItem is string;
            ToolTip.SetTip(pullButton, pullButton.IsEnabled ? null : "Choose a branch first.");
        }

        branchCombo.SelectionChanged += (_, _) => UpdatePullButton();
        UpdatePullButton();
    }
}
