using Avalonia;
using Avalonia.Controls;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.App.Views;

public sealed class DiffPreviewDialog : DialogBase
{
    public DiffPreviewDialog(
        string title,
        string header,
        IReadOnlyList<DiffLine> lines,
        Func<Task<IReadOnlyList<DiffLine>>>? showAnyway = null)
        : base(title, DialogSize.Large, header)
    {
        Width = 1000;
        Height = 700;
        MinHeight = 400;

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
        AddCancelButton("Close", () => Close(), isDefault: true);
    }
}
