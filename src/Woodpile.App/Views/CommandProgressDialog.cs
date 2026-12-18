using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Woodpile.App.Views;

public sealed class CommandProgressDialog : DialogBase
{
    private readonly TextBox _logBox;
    private readonly ProgressBar _progressBar;
    private readonly Button _cancelButton;
    private readonly Button _closeButton;
    private readonly CheckBox _showOutputCheck;
    private readonly StringBuilder _buffer = new();

    public CommandProgressDialog(string title, bool showFullOutput, Action<bool>? onShowFullOutputChanged = null)
        : base(title)
    {
        Width = 900;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;

        _progressBar = new ProgressBar
        {
            IsIndeterminate = true,
            Maximum = 100,
            Height = 22,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _logBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono"),
            FontSize = ResourceDouble("UiFont12", 12),
            Height = 220,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Top,
            IsVisible = showFullOutput,
        };
        _showOutputCheck = new CheckBox { Content = "Show full output", IsChecked = showFullOutput };
        _showOutputCheck.IsCheckedChanged += (_, _) =>
        {
            var enabled = _showOutputCheck.IsChecked == true;
            _logBox.IsVisible = enabled;
            onShowFullOutputChanged?.Invoke(enabled);
        };

        SetBody(new StackPanel
        {
            Spacing = 8,
            Children =
            {
                _progressBar,
                _showOutputCheck,
                _logBox,
            },
        });

        _cancelButton = AddButton("Cancel", () => Cancellation.Cancel(), DialogButtonKind.Outline);
        _cancelButton.Click += (_, _) => _cancelButton.IsEnabled = false;
        _closeButton = AddPrimaryButton("Close", () => Close());
        _closeButton.IsVisible = false;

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
            _progressBar.Foreground = ResourceBrush("WpOkBrush");
            Append("\nCompleted successfully.\n");
        }
        else
        {
            _progressBar.Foreground = ResourceBrush("WpDangerBrush");
            Append($"\n{error}\n");
        }
    }
}
