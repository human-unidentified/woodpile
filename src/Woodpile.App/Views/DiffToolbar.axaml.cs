using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace Woodpile.App.Views;

/// <summary>The buttons in the header of a diff.</summary>
public sealed partial class DiffToolbar : StackPanel
{
    public DiffToolbar() => InitializeComponent();

    private void OnOptionsOpened(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(
            () => IgnoreLineEndingsOption.Focus(NavigationMethod.Tab),
            DispatcherPriority.Loaded);
}
