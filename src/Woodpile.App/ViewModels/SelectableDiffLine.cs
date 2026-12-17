using CommunityToolkit.Mvvm.ComponentModel;

namespace Woodpile.App.ViewModels;

public partial class SelectableDiffLine : ObservableObject
{
    public SelectableDiffLine(int hunkIndex, int lineIndex, string label)
    {
        HunkIndex = hunkIndex;
        LineIndex = lineIndex;
        Label = label;
    }

    public int HunkIndex { get; }

    public int LineIndex { get; }

    public string Label { get; }

    [ObservableProperty]
    private bool _isSelected;
}
