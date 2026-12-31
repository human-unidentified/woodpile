using Avalonia.Controls;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class ChangesView
{
    private const int ComfortableListRows = 3;
    private const int ComfortableMessageLines = 4;
    private const int LowMessageLines = 2;
    private const int MaxMessageLines = 10;

    private double _changesRowHeight = 32;

    internal void Fit()
    {
        FitChangesColumn();
        FitChangesDiffHeader();
    }

    // A low window: the message box gives its space first, then the panel gets smaller paddings,
    // and at last the column scrolls. The Commit button stays outside the scroll area.
    private void FitChangesColumn()
    {
        var viewport = ChangesColumnScroller.Bounds.Height;
        if (!ChangesGrid.IsEffectivelyVisible || viewport <= 0)
        {
            return;
        }

        var row = (StagedChangesList.ContainerFromIndex(0) ?? UnstagedChangesList.ContainerFromIndex(0))?.Bounds.Height;
        if (row > 0)
        {
            _changesRowHeight = row.Value;
        }

        var line = Math.Ceiling(CommitMessageBox.FontSize * 1.35);
        var messageChrome = CommitMessageBox.Padding.Top + CommitMessageBox.Padding.Bottom
            + CommitMessageBox.BorderThickness.Top + CommitMessageBox.BorderThickness.Bottom;
        // All parts at their comfortable size. It comes from the row height, not from the current size
        // of the headers, because the compact class changes them.
        var comfortableHeight = (2 * (_changesRowHeight + UiTokens.Space(12)))
            + (2 * ComfortableListRows * _changesRowHeight)
            + (2 * _changesRowHeight)
            + (ComfortableMessageLines * line) + messageChrome
            + (5 * UiTokens.Space(8));
        var compact = ChangesColumn.Bounds.Height < comfortableHeight;
        ChangesGrid.Classes.Set("compact", compact);

        var minLines = compact ? LowMessageLines : ComfortableMessageLines;
        var withoutMessage = StagedChangesHeader.Bounds.Height
            + UnstagedChangesHeader.Bounds.Height + UnstagedChangesHeader.Margin.Top + UnstagedChangesHeader.Margin.Bottom
            + CommitMessagePanel.Bounds.Height - CommitMessageBox.Bounds.Height;
        var free = viewport - withoutMessage - (2 * ComfortableListRows * _changesRowHeight) - messageChrome;
        var maxLines = Math.Clamp((int)Math.Floor(free / line), minLines, compact ? minLines : MaxMessageLines);
        if (CommitMessageBox.MinLines != minLines || CommitMessageBox.MaxLines != maxLines)
        {
            CommitMessageBox.MinLines = minLines;
            CommitMessageBox.MaxLines = maxLines;
        }

        var rows = ChangesColumnContent.RowDefinitions;
        rows[1].MinHeight = _changesRowHeight;
        rows[3].MinHeight = _changesRowHeight;

        var needed = withoutMessage + (minLines * line) + messageChrome + (2 * _changesRowHeight);
        var height = Math.Max(viewport, Math.Ceiling(needed));
        if (ChangesColumnContent.Height != height)
        {
            ChangesColumnContent.Height = height;
        }

        var gutter = height > viewport ? UiTokens.Thickness("WpScrollBarGutter") : default;
        if (ChangesColumnScroller.Padding != gutter)
        {
            ChangesColumnScroller.Padding = gutter;
        }
    }

    // A narrow diff pane: the buttons go under the file name, so the name stays readable.
    // The room for all buttons counts also when they are hidden. A click in the diff must never move its lines.
    private void FitChangesDiffHeader()
    {
        var available = ChangesDiffHeader.Bounds.Width;
        if (available <= 0)
        {
            return;
        }

        var hasFileActions = DataContext is MainWindowViewModel { ActiveTab.CanShowWorkingDiffActions: true };
        var counted = hasFileActions
            ? ChangesDiffRuler.Buttons.Append(ChangesSubmodulesButton)
            : ChangesDiffActions.Children;
        var widths = counted.Where(button => button.IsVisible).Select(button => button.DesiredSize.Width).ToList();
        var buttons = widths.Sum() + (widths.Count * UiTokens.Space(8))
            + ChangesDiffToolbar.DesiredSize.Width + UiTokens.Space(8);
        var wrapped = DiffHeaderFit.Wraps(available, UiTokens.Size("UiFont12"), UiTokens.Space(12), buttons);

        // A very narrow pane needs two lines for all buttons. It keeps both, also while fewer buttons show.
        var lines = wrapped ? DiffHeaderFit.Lines(widths, UiTokens.Space(4), available - (2 * UiTokens.Space(8))) : 1;
        var height = lines > 1
            ? (lines * ChangesDiffRuler.Buttons.First().DesiredSize.Height) + ((lines - 1) * UiTokens.Space(4))
            : 0;
        if (ChangesDiffActions.MinHeight != height)
        {
            ChangesDiffActions.MinHeight = height;
        }

        if (wrapped == (Grid.GetRow(ChangesDiffActions) == 1))
        {
            return;
        }

        Grid.SetRow(ChangesDiffActions, wrapped ? 1 : 0);
        Grid.SetColumn(ChangesDiffActions, wrapped ? 0 : 1);
        Grid.SetColumnSpan(ChangesDiffActions, wrapped ? 3 : 1);
        Grid.SetColumnSpan(ChangesDiffTitle, wrapped ? 2 : 1);
        ChangesDiffHeader.Classes.Set("wrapped", wrapped);
    }
}
