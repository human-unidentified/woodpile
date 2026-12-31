using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Model;
using Woodpile.Platform.Storage;

namespace Woodpile.App.ViewModels;

/// <summary>How every diff of the window looks: the view, the ignore options and the font.</summary>
public sealed partial class DiffDisplayViewModel : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInline))]
    [NotifyPropertyChangedFor(nameof(IsSideBySide))]
    private DiffViewMode _mode = DiffViewMode.Inline;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HidesChanges))]
    [NotifyPropertyChangedFor(nameof(OptionsToolTip))]
    [NotifyPropertyChangedFor(nameof(OptionsName))]
    private bool _ignoreLineEndingChanges;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HidesChanges))]
    [NotifyPropertyChangedFor(nameof(OptionsToolTip))]
    [NotifyPropertyChangedFor(nameof(OptionsName))]
    private bool _ignoreWhitespaceChanges;

    [ObservableProperty]
    private bool _compactLineHeight;

    [ObservableProperty]
    private ImageDiffMode _imageMode;

    [ObservableProperty]
    private FontSelection _font = new(
        Settings.UiSettings.DefaultDiffFontFamily,
        Settings.UiSettings.DefaultDiffFontSize,
        FontSelection.ParseWeight(Settings.UiSettings.DefaultFontWeight));

    public bool IsInline => Mode == DiffViewMode.Inline;

    public bool IsSideBySide => Mode == DiffViewMode.SideBySide;

    public DiffWhitespace Whitespace =>
        IgnoreWhitespaceChanges ? DiffWhitespace.IgnoreAll
        : IgnoreLineEndingChanges ? DiffWhitespace.IgnoreLineEndings
        : DiffWhitespace.Exact;

    public bool HidesChanges => Whitespace != DiffWhitespace.Exact;

    public string OptionsToolTip => HidesChanges ? "Diff options. Some changes are hidden." : "Diff options";

    public string OptionsName => HidesChanges ? "Diff options, some changes are hidden" : "Diff options";

    public void ShowHiddenChanges()
    {
        IgnoreLineEndingChanges = false;
        IgnoreWhitespaceChanges = false;
    }
}
