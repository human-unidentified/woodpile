using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Woodpile.App.Views;

public sealed class WorktreeProgressDialog : Window
{
    private readonly int _stepCount;
    private readonly ProgressBar _progressBar;
    private readonly TextBlock _stepText;
    private readonly TextBox _logBox;
    private readonly Button _cancelButton;
    private readonly Button _closeButton;
    private readonly StringBuilder _buffer = new();

    public WorktreeProgressDialog(string title, int stepCount)
    {
        _stepCount = Math.Max(1, stepCount);
        Title = title;
        Width = 620;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = _stepCount,
            Value = 0,
            Height = 18,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _stepText = new TextBlock { FontSize = 12 };
        _logBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono"),
            FontSize = 11,
            Height = 140,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        _cancelButton = new Button { Content = "Cancel", MinWidth = 80 };
        _cancelButton.Click += (_, _) =>
        {
            Cancellation.Cancel();
            _cancelButton.IsEnabled = false;
            _cancelButton.Content = "Cancelling...";
        };
        _closeButton = new Button
        {
            Content = "Close",
            HorizontalAlignment = HorizontalAlignment.Right,
            IsVisible = false,
            MinWidth = 80,
        };
        _closeButton.Click += (_, _) => Close();

        var topRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        topRow.Children.Add(_progressBar);
        Grid.SetColumn(_cancelButton, 1);
        _cancelButton.Margin = new Thickness(8, 0, 0, 0);
        topRow.Children.Add(_cancelButton);

        var root = new StackPanel { Margin = new Thickness(12), Spacing = 8 };
        root.Children.Add(topRow);
        root.Children.Add(_stepText);
        root.Children.Add(_logBox);
        root.Children.Add(_closeButton);
        Content = root;

        Closed += (_, _) => Cancellation.Cancel();
    }

    public CancellationTokenSource Cancellation { get; } = new();

    public void SetStep(int step, string text)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => SetStep(step, text));
            return;
        }

        _progressBar.Value = Math.Clamp(step, 0, _stepCount);
        _stepText.Text = text;
        Append($"[{step}/{_stepCount}] {text}\n");
    }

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

    public void Complete(bool success, string? message = null)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Complete(success, message));
            return;
        }

        _progressBar.Value = success ? _stepCount : _progressBar.Value;
        _progressBar.Foreground = new SolidColorBrush(success ? Color.Parse("#4CAF50") : Color.Parse("#D32F2F"));
        _stepText.Text = message ?? (success ? "Completed." : "Failed.");
        _cancelButton.IsVisible = false;
        _closeButton.IsVisible = true;
    }
}
