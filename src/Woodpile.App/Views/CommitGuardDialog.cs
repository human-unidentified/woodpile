using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;

namespace Woodpile.App.Views;

public sealed class CommitGuardDialog : DialogBase
{
    public CommitGuardDialog(CommitGuardDialogRequest request)
        : base("Check before commit", new DialogSizing(760, 420, 560, 320, DialogResize.Both))
    {
        var report = request.Report;
        var message = new TextBlock { Text = Message(report), TextWrapping = TextWrapping.Wrap };
        var warning = CreateWarning(message);
        warning.IsVisible = true;
        var list = new ListBox
        {
            ItemsSource = report.Findings.Select(CreateRow).ToList(),
            Background = Brushes.Transparent,
            Padding = ScrollGutter,
            IsVisible = report.Findings.Count > 0,
        };
        list.Classes.Add("flat");
        SetBody(FormRows(1, warning, list));

        var allow = AddFooterLeftButton("Do not warn again", () =>
        {
            if (list.SelectedIndex >= 0)
            {
                Close(new CommitGuardDialogResult(report.Findings[list.SelectedIndex]));
            }
        });
        allow.IsVisible = report.Findings.Count > 0;
        allow.IsEnabled = false;
        ToolTip.SetShowOnDisabled(allow, true);
        ToolTip.SetTip(allow, "Select a row. Woodpile does not warn about it again in this repository until it changes.");
        list.SelectionChanged += (_, _) => allow.IsEnabled = list.SelectedIndex >= 0;

        AddCancelButton(isDefault: true);
        var commit = AddDangerButton("Commit anyway", () => Close(new CommitGuardDialogResult(Allow: null)));
        ToolTip.SetTip(commit, "Commit the staged changes as they are (git commit).");
    }

    private static string Message(CommitGuardReport report)
    {
        if (report.Staged is null)
        {
            return "Woodpile could not check the staged changes. Nothing is committed yet.";
        }

        var text = report.Findings.Count > 0
            ? "The staged changes can hold secrets or large files. Nothing is committed yet."
            : "Nothing is committed yet.";
        return report.UncheckedFiles == 0
            ? text
            : string.Create(CultureInfo.CurrentCulture, $"{text} Files not checked, because the check reached its limit: {report.UncheckedFiles}.");
    }

    private static Control CreateRow(CommitGuardFinding finding)
    {
        var place = finding.Line is { } line
            ? string.Create(CultureInfo.InvariantCulture, $"{finding.Path}:{line}")
            : finding.Path;
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("160,*,Auto"),
            ColumnSpacing = UiTokens.Space(12),
        };
        var title = new TextBlock { Text = finding.Title, TextTrimming = TextTrimming.CharacterEllipsis };
        var path = new TextBlock { Text = place, TextTrimming = TextTrimming.PrefixCharacterEllipsis };
        var preview = new TextBlock { Text = finding.Preview, VerticalAlignment = VerticalAlignment.Center, Classes = { "mono" } };
        Grid.SetColumn(path, 1);
        Grid.SetColumn(preview, 2);
        grid.Children.Add(title);
        grid.Children.Add(path);
        grid.Children.Add(preview);
        ToolTip.SetTip(grid, $"{finding.Title}\n{place}");
        Avalonia.Automation.AutomationProperties.SetName(grid, $"{finding.Title}, {place}");
        return grid;
    }
}
