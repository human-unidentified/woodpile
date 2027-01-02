using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace Woodpile.App.Views;

public sealed partial class DiffFindBar : UserControl
{
    public DiffFindBar()
    {
        InitializeComponent();
        FindBox.TextChanged += (_, _) => TextChanged?.Invoke(this, EventArgs.Empty);
        FindBox.KeyDown += OnFindKeyDown;
        CloseButton.Click += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? TextChanged;
    public event EventHandler<int>? NavigateRequested;
    public event EventHandler? CloseRequested;

    public string SearchText => FindBox.Text ?? string.Empty;

    public void SetStatus(int current, int total) => FindStatus.Text = $"{current} of {total}";

    public void FocusSearch()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (IsEffectivelyVisible)
            {
                FindBox.Focus();
                FindBox.SelectAll();
            }
        }, DispatcherPriority.Loaded);
    }

    private void OnFindKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            NavigateRequested?.Invoke(this, e.KeyModifiers == KeyModifiers.Shift ? -1 : 1);
            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }
}
