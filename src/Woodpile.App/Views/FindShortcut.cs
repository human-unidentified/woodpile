using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

internal sealed class FindShortcut
{
    private readonly Window _window;
    private readonly Menu _menu;
    private Control? _focusBeforeMenu;
    private bool _menuFocusCaptured;

    public FindShortcut(Window window, Menu menu)
    {
        _window = window;
        _menu = menu;
        window.AddHandler(InputElement.GotFocusEvent, OnGotFocus, RoutingStrategies.Tunnel, handledEventsToo: true);
        menu.AddHandler(InputElement.PointerPressedEvent, OnMenuPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        menu.Closed += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (!_menu.IsOpen)
            {
                _menuFocusCaptured = false;
            }
        });
    }

    public void FromMenu(MainWindowViewModel viewModel, BlameView blame, TextBox search)
    {
        _menuFocusCaptured = false;
        Find(viewModel, _focusBeforeMenu, blame, search);
    }

    public static void Find(MainWindowViewModel viewModel, Control? focused, BlameView blame, TextBox search)
    {
        if (Ancestor<DiffViewControl>(focused) is { IsEffectivelyVisible: true } diff)
        {
            diff.OpenFind();
            return;
        }

        if (viewModel.ActiveTab is { IsBlameView: true })
        {
            blame.OpenFind();
            return;
        }

        if (viewModel.ActiveTab is { } tab)
        {
            tab.IsChangesView = false;
            tab.FileHistory.Close();
        }

        search.Focus();
        search.SelectAll();
    }

    private void OnGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (!_menuFocusCaptured && e.Source is Control control && !ReferenceEquals(control, _window)
            && Ancestor<MenuItem>(control) is null && Ancestor<Menu>(control) != _menu)
        {
            _focusBeforeMenu = control;
        }
    }

    private void OnMenuPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is not Control source || Ancestor<MenuItem>(source) is null)
        {
            return;
        }

        var focused = _window.FocusManager?.GetFocusedElement() as Control;
        if (focused is not null && Ancestor<Menu>(focused) != _menu && Ancestor<MenuItem>(focused) is null)
        {
            _focusBeforeMenu = focused;
        }

        _menuFocusCaptured = true;
    }

    private static T? Ancestor<T>(Control? control) where T : Control
    {
        for (Visual? visual = control; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is T match)
            {
                return match;
            }
        }

        return null;
    }
}
