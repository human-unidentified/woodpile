using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>The blame page for one file. The window that shows it sets <see cref="ViewModel"/>.</summary>
public partial class BlameView : UserControl
{
    public static readonly StyledProperty<BlameViewModel?> ViewModelProperty =
        AvaloniaProperty.Register<BlameView, BlameViewModel?>(nameof(ViewModel));

    public static readonly StyledProperty<Typeface?> DiffTypefaceProperty =
        AvaloniaProperty.Register<BlameView, Typeface?>(nameof(DiffTypeface));

    public static readonly StyledProperty<double> DiffFontSizeProperty =
        AvaloniaProperty.Register<BlameView, double>(nameof(DiffFontSize), MonoTextMetrics.DefaultFontSize);

    private BlameViewModel? _subscribed;

    public BlameView()
    {
        InitializeComponent();
    }

    public BlameViewModel? ViewModel
    {
        get => GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    public Typeface? DiffTypeface
    {
        get => GetValue(DiffTypefaceProperty);
        set => SetValue(DiffTypefaceProperty, value);
    }

    public double DiffFontSize
    {
        get => GetValue(DiffFontSizeProperty);
        set => SetValue(DiffFontSizeProperty, value);
    }

    /// <summary>Gives the keyboard focus to the blame lines.</summary>
    public void FocusLines() => BlameControl.Focus();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ViewModelProperty)
        {
            AttachViewModel(ViewModel);
        }
        else if (change.Property == DiffTypefaceProperty)
        {
            BlameControl.DiffTypeface = DiffTypeface;
        }
        else if (change.Property == DiffFontSizeProperty)
        {
            BlameControl.DiffFontSize = DiffFontSize;
        }
    }

    private void AttachViewModel(BlameViewModel? viewModel)
    {
        if (_subscribed is not null)
        {
            _subscribed.ScrollRequested -= OnScrollRequested;
            _subscribed.CommitMessageLoaded -= OnCommitMessageLoaded;
        }

        _subscribed = viewModel;
        PageRoot.DataContext = viewModel;
        BlameControl.MessageProvider = viewModel is null ? null : viewModel.GetCommitMessage;
        if (viewModel is not null)
        {
            viewModel.ScrollRequested += OnScrollRequested;
            viewModel.CommitMessageLoaded += OnCommitMessageLoaded;
        }
    }

    private void OnScrollRequested(object? sender, int line) =>
        Dispatcher.UIThread.Post(() => BlameControl.ScrollToLine(line), DispatcherPriority.Loaded);

    private void OnCommitMessageLoaded(object? sender, string sha) => BlameControl.RefreshToolTip();
}
