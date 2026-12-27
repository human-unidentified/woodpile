using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Woodpile.App.Views;

public sealed partial class HistoryFilterPanel : UserControl
{
    public HistoryFilterPanel()
    {
        InitializeComponent();
    }

    public event EventHandler? ClearFilterRequested;

    public void FocusInitial()
    {
        if (AuthorSearchBox.IsEffectivelyVisible)
        {
            AuthorSearchBox.Focus();
        }
        else
        {
            DatePresetBox.Focus();
        }
    }

    private void OnClearFilterClick(object? sender, RoutedEventArgs e) =>
        ClearFilterRequested?.Invoke(this, EventArgs.Empty);
}
