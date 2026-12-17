using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Woodpile.App.Views;

public sealed class CommandProgressDialog : Window
{
    private readonly TextBox _logBox;
    private readonly ProgressBar _progressBar;
    private readonly Button _cancelButton;
    private readonly Button _closeButton;
    private readonly CheckBox _showOutputCheck;
    private readonly StringBuilder _buffer = new();

    public CommandProgressDialog(string title, bool showFullOutput, Action<bool>? onShowFullOutputChanged = null)
    {
        Title = title;
        Width = 900;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _progressBar = new ProgressBar
        {
            IsIndeterminate = true,
            Maximum = 100,
            Height = 22,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _cancelButton = new Button { Content = "Cancel", MinWidth = 80 };
        _cancelButton.Click += (_, _) =>
        {
            Cancellation.Cancel();
            _cancelButton.IsEnabled = false;
        };
        _logBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono"),
            FontSize = 12,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        _closeButton = new Button
        {
            Content = "Close",
            HorizontalAlignment = HorizontalAlignment.Right,
            IsVisible = false,
            MinWidth = 80,
        };
        _closeButton.Click += (_, _) => Close();

        _showOutputCheck = new CheckBox { Content = "Show full output", IsChecked = showFullOutput };
        _showOutputCheck.IsCheckedChanged += (_, _) =>
        {
            var enabled = _showOutputCheck.IsChecked == true;
            _logBox.IsVisible = enabled;
            AdjustHeight(enabled);
            onShowFullOutputChanged?.Invoke(enabled);
        };

        var topRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        topRow.Children.Add(_progressBar);
        Grid.SetColumn(_cancelButton, 1);
        _cancelButton.Margin = new Thickness(8, 0, 0, 0);
        topRow.Children.Add(_cancelButton);

        var root = new Grid { Margin = new Thickness(12), RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing = 8 };
        root.Children.Add(topRow);
        Grid.SetRow(_showOutputCheck, 1);
        root.Children.Add(_showOutputCheck);
        Grid.SetRow(_logBox, 2);
        _logBox.IsVisible = showFullOutput;
        root.Children.Add(_logBox);
        Grid.SetRow(_closeButton, 3);
        root.Children.Add(_closeButton);
        Content = root;
        AdjustHeight(showFullOutput);

        Closed += (_, _) => Cancellation.Cancel();
    }

    public CancellationTokenSource Cancellation { get; } = new();

    public bool ShowFullOutput => _showOutputCheck.IsChecked == true;

    public void Append(string chunk)
    {
        if (string.IsNullOrEmpty(chunk))
        {
            return;
        }

        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Append(chunk));
            return;
        }

        _buffer.Append(chunk);
        _logBox.Text = _buffer.ToString();
        _logBox.CaretIndex = _logBox.Text?.Length ?? 0;
    }

    public void Complete(string? error)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Complete(error));
            return;
        }

        _progressBar.IsIndeterminate = false;
        _progressBar.Value = 100;
        _cancelButton.IsEnabled = false;
        _closeButton.IsVisible = true;
        if (string.IsNullOrEmpty(error))
        {
            _progressBar.Foreground = new SolidColorBrush(Color.Parse("#4CAF50"));
            Append("\nCompleted successfully.\n");
        }
        else
        {
            _progressBar.Foreground = new SolidColorBrush(Color.Parse("#D32F2F"));
            Append($"\n{error}\n");
        }
    }

    private void AdjustHeight(bool fullOutput)
    {
        MinHeight = fullOutput ? 220 : 100;
        Height = fullOutput ? 360 : 122;
    }
}
