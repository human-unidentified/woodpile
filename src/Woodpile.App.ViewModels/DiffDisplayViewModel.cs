using Woodpile.Git.Model;
using Woodpile.Platform.Storage;

namespace Woodpile.App.ViewModels;

/// <summary>How every diff of the window looks: the view, the ignore options and the font.</summary>
public sealed class DiffDisplayViewModel : ViewModelBase
{
    private readonly Func<Settings.UiSettings> _settings;

    public DiffDisplayViewModel() : this(CreateDefaultSettingsProvider())
    {
    }

    internal DiffDisplayViewModel(Func<Settings.UiSettings> settings)
    {
        _settings = settings;
    }

    public DiffViewMode Mode
    {
        get => ParseDiffMode(_settings().DiffViewMode);
        set
        {
            var settings = _settings();
            if (SetProperty(ParseDiffMode(settings.DiffViewMode), value, settings, static (section, mode) => section.DiffViewMode = ToSetting(mode)))
            {
                OnPropertyChanged(nameof(IsInline));
                OnPropertyChanged(nameof(IsSideBySide));
            }
        }
    }

    public bool IgnoreLineEndingChanges
    {
        get => _settings().DiffIgnoreLineEndings;
        set
        {
            var settings = _settings();
            if (SetProperty(settings.DiffIgnoreLineEndings, value, settings, static (section, ignore) => section.DiffIgnoreLineEndings = ignore))
            {
                NotifyWhitespaceOptionChanged();
            }
        }
    }

    public bool IgnoreWhitespaceChanges
    {
        get => _settings().DiffIgnoreWhitespace;
        set
        {
            var settings = _settings();
            if (SetProperty(settings.DiffIgnoreWhitespace, value, settings, static (section, ignore) => section.DiffIgnoreWhitespace = ignore))
            {
                NotifyWhitespaceOptionChanged();
            }
        }
    }

    public bool CompactLineHeight
    {
        get => _settings().DiffCompactLineHeight;
        set
        {
            var settings = _settings();
            SetProperty(settings.DiffCompactLineHeight, value, settings, static (section, compact) => section.DiffCompactLineHeight = compact);
        }
    }

    public ImageDiffMode ImageMode
    {
        get => ParseImageMode(_settings().ImageDiffMode);
        set
        {
            var settings = _settings();
            SetProperty(ParseImageMode(settings.ImageDiffMode), value, settings, static (section, mode) => section.ImageDiffMode = mode.ToString());
        }
    }

    public FontSelection Font
    {
        get
        {
            var settings = _settings();
            return new FontSelection(
                DiffFontSettings.ReadFamily(settings.DiffFontFamily, Settings.UiSettings.DefaultDiffFontFamily),
                DiffFontSettings.ReadSize(settings.DiffFontSize, Settings.UiSettings.DefaultDiffFontSize),
                FontSelection.ParseWeight(settings.DiffFontWeight)).Normalize();
        }
        set
        {
            var settings = _settings();
            var normalized = value.Normalize();
            SetProperty(Font, normalized, settings, static (section, font) =>
            {
                section.DiffFontFamily = font.Family;
                section.DiffFontSize = font.Size;
                section.DiffFontWeight = font.Weight.ToString();
            });
        }
    }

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

    private static Func<Settings.UiSettings> CreateDefaultSettingsProvider()
    {
        var settings = new Settings.UiSettings();
        return () => settings;
    }

    private static DiffViewMode ParseDiffMode(string? mode) =>
        string.Equals(mode, nameof(DiffViewMode.SideBySide), StringComparison.OrdinalIgnoreCase)
            ? DiffViewMode.SideBySide
            : DiffViewMode.Inline;

    private static string ToSetting(DiffViewMode mode) =>
        mode == DiffViewMode.SideBySide ? nameof(DiffViewMode.SideBySide) : nameof(DiffViewMode.Inline);

    private static ImageDiffMode ParseImageMode(string? mode) =>
        string.Equals(mode, nameof(ImageDiffMode.Swipe), StringComparison.OrdinalIgnoreCase) ? ImageDiffMode.Swipe
        : string.Equals(mode, nameof(ImageDiffMode.OnionSkin), StringComparison.OrdinalIgnoreCase) ? ImageDiffMode.OnionSkin
        : ImageDiffMode.TwoUp;

    private void NotifyWhitespaceOptionChanged()
    {
        OnPropertyChanged(nameof(HidesChanges));
        OnPropertyChanged(nameof(OptionsToolTip));
        OnPropertyChanged(nameof(OptionsName));
    }
}
