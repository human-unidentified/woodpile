using Avalonia;
using Woodpile.App.Controls;
using Woodpile.Git.Model;

namespace Woodpile.App.Views;

public sealed class DiffPreviewDialog : DialogBase
{
    public DiffPreviewDialog(string title, string header, IReadOnlyList<DiffLine> lines)
        : base(title, DialogSize.Large, header)
    {
        Width = 1000;
        Height = 700;
        MinHeight = 400;

        var view = new DiffViewControl { Lines = lines };
        SetBody(view);
        // A closed window stays in its visual tree. Without the lines the view stops the load and frees the colors.
        Closed += (_, _) => view.Lines = null;
        AddCancelButton("Close", () => Close(), isDefault: true);
    }
}
