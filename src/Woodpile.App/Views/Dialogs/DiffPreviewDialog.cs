using System.ComponentModel;
using Avalonia.Controls;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.App.Views;

public sealed class DiffPreviewDialog : DialogBase
{
    public DiffPreviewDialog(string title, string header, DiffPreviewViewModel diff)
        : this(title, header)
    {
        var pane = new DiffPane
        {
            Display = diff.Display,
            LargeDiff = diff.LargeDiff,
            Lines = diff.Lines,
            HiddenNotice = diff.HiddenNotice,
        };
        SetBody(pane);

        void OnDiffPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            pane.Lines = diff.Lines;
            pane.HiddenNotice = diff.HiddenNotice;
        }

        void OnReloadRequested() => _ = UiErrorBoundary.RunUiAsync(this, diff.LoadAsync, "Show diff");

        diff.PropertyChanged += OnDiffPropertyChanged;
        diff.ReloadRequested += OnReloadRequested;
        Closed += (_, _) =>
        {
            diff.PropertyChanged -= OnDiffPropertyChanged;
            diff.ReloadRequested -= OnReloadRequested;
            // A closed window stays in its visual tree. Without the lines the view stops the load and frees the colors.
            pane.Lines = null;
        };
    }

    public DiffPreviewDialog(
        string title,
        string header,
        IReadOnlyList<DiffLine> lines,
        Func<Task<IReadOnlyList<DiffLine>>>? showAnyway = null)
        : this(title, header)
    {
        var view = new DiffViewControl { Lines = lines };
        if (showAnyway is not null && lines.Any(LargeDiffState.IsLargeLine))
        {
            var large = new LargeDiffState();
            large.Begin(header, () => _ = UiErrorBoundary.RunUiAsync(
                this,
                async () =>
                {
                    var all = await showAnyway();
                    if (IsVisible)
                    {
                        view.Lines = all;
                    }
                },
                "Show diff"));
            large.Notice = LargeDiffState.SomeMessage;
            var notice = new LargeDiffNotice { DataContext = large };
            DockPanel.SetDock(notice, Dock.Top);
            SetBody(new DockPanel { Children = { notice, view } });
        }
        else
        {
            SetBody(view);
        }

        // A closed window stays in its visual tree. Without the lines the view stops the load and frees the colors.
        Closed += (_, _) => view.Lines = null;
    }

    private DiffPreviewDialog(string title, string header)
        : base(title, DialogSize.Large, header)
    {
        Width = 1000;
        Height = 700;
        MinHeight = 400;
        AddCancelButton("Close", () => Close(), isDefault: true);
    }
}
