using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;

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
        string selectedRemote,
        string selectedRemoteBranch,
        bool commitMerged,
        bool includeMessages,
        bool noFastForward,
        bool rebase,
        bool fastForwardOnly,
        Func<string, Task<IReadOnlyList<string>>> loadRemoteBranches,
        int? behind = null)
        : base("Pull", DialogSizing.WidthOnly(520))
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

        var branches = remoteBranches.ToList();
        var branchCombo = new ComboBox
        {
            ItemsSource = branches,
            HorizontalAlignment = HorizontalAlignment.Stretch,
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
        remoteCombo.SelectionChanged += (_, _) =>
        {
            UpdateUrl();
            var local = remoteBranches.ToList();
            branchCombo.ItemsSource = local;
            if (!local.Contains(selectedRemoteBranch, StringComparer.Ordinal) && local.Count > 0)
            {
                branchCombo.SelectedItem = local[0];
            }
        };
        UpdateUrl();
        branchCombo.SelectedItem = branches.Contains(selectedRemoteBranch, StringComparer.Ordinal)
            ? selectedRemoteBranch
            : branches.FirstOrDefault();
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
                var loaded = await loadRemoteBranches(remote);
                branches = loaded.ToList();
                branchCombo.ItemsSource = branches;
                if (!branches.Contains(selectedRemoteBranch, StringComparer.Ordinal) && branches.Count > 0)
                {
                    branchCombo.SelectedItem = branches[0];
                }
            }
            finally
            {
                refreshButton.IsEnabled = true;
            }
        }, "Refresh branches");

        var initialMode = rebase
            ? RebaseMode
            : fastForwardOnly
                ? FastForwardOnlyMode
                : MergeMode;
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
        AddPrimaryButton("Pull", () =>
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
    }
}
