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
    private readonly TextBlock _statusText;
    private readonly StringBuilder _buffer = new();

    public CommandProgressDialog(string title)
    {
        Title = title;
        Width = 680;
        Height = 380;
        MinWidth = 460;
        MinHeight = 240;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _statusText = new TextBlock { Text = "Running...", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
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

        var cancelButton = new Button { Content = "Cancel", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        cancelButton.Click += (_, _) =>
        {
            Cancellation.Cancel();
            _statusText.Text = "Cancelling...";
        };

        var dock = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(_statusText, Dock.Top);
        dock.Children.Add(_statusText);
        DockPanel.SetDock(cancelButton, Dock.Bottom);
        dock.Children.Add(cancelButton);
        dock.Children.Add(_logBox);
        Content = dock;

        Closed += (_, _) => Cancellation.Cancel();
    }

    public CancellationTokenSource Cancellation { get; } = new();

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
}
