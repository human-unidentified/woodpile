using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public partial class MainWindowViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HidesDiffChanges))]
    [NotifyPropertyChangedFor(nameof(DiffOptionsToolTip))]
    [NotifyPropertyChangedFor(nameof(DiffOptionsName))]
    private bool _ignoreLineEndingChanges;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HidesDiffChanges))]
    [NotifyPropertyChangedFor(nameof(DiffOptionsToolTip))]
    [NotifyPropertyChangedFor(nameof(DiffOptionsName))]
    private bool _ignoreWhitespaceChanges;

    public DiffWhitespace DiffWhitespace =>
        IgnoreWhitespaceChanges ? DiffWhitespace.IgnoreAll
        : IgnoreLineEndingChanges ? DiffWhitespace.IgnoreLineEndings
        : DiffWhitespace.Exact;

    public bool HidesDiffChanges => DiffWhitespace != DiffWhitespace.Exact;

    public string DiffOptionsToolTip => HidesDiffChanges ? "Diff options. Some changes are hidden." : "Diff options";

    public string DiffOptionsName => HidesDiffChanges ? "Diff options, some changes are hidden" : "Diff options";

    public void ShowHiddenDiffChanges()
    {
        IgnoreLineEndingChanges = false;
        IgnoreWhitespaceChanges = false;
    }

    partial void OnIgnoreLineEndingChangesChanged(bool value) => ApplyDiffOptions();

    partial void OnIgnoreWhitespaceChangesChanged(bool value) => ApplyDiffOptions();

    private void ApplyDiffOptions()
    {
        foreach (var tab in Tabs)
        {
            tab.DiffWhitespace = DiffWhitespace;
        }

        if (!_suppressSave)
        {
            SaveSettings();
        }
    }
}
