using Avalonia;
using Woodpile.App.Controls;
using Woodpile.Core.Model;

namespace Woodpile.App.Views;

public sealed class DiffPreviewDialog : DialogBase
{
    public DiffPreviewDialog(string title, string header, IReadOnlyList<DiffLine> lines)
        : base(title, header)
    {
        Width = 1000;
        Height = 700;
        MinWidth = 640;
        MinHeight = 400;

        SetBody(new DiffViewControl { Lines = lines });
        AddPrimaryButton("Close", () => Close(), isDefault: true, isCancel: true);
    }
}
