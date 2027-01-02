using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;

namespace Woodpile.App.Views;

public sealed class RecentRepositoriesDialog : DialogBase
{
    private readonly List<RecentRepositoryRow> _rows;
    private readonly Action<string> _remove;
    private readonly Func<string, string?> _readBranch;
    private readonly Dictionary<string, string> _branches = [];
    private readonly Dictionary<string, Action<string>> _showBranch = [];
    private readonly TextBox _search = new() { PlaceholderText = "Name or path" };
    private readonly ListBox _list = new() { Classes = { "flat" }, Padding = ScrollGutter };
    private readonly TextBlock _emptyText = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Top,
        Classes = { "caption", "muted" },
    };

    private readonly Button _removeButton;
    private readonly Button _openButton;

    public RecentRepositoriesDialog(RecentRepositoriesDialogRequest request)
        : base("Recent repositories", new DialogSizing(640, 480, 480, 320, DialogResize.Both))
    {
        _rows = [.. request.Rows];
        _remove = request.Remove;
        _readBranch = request.ReadBranch;

        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(_search, "Search recent repositories");
        AutomationProperties.SetName(_list, "Recent repositories");
        var listArea = new Panel { Children = { _list, _emptyText } };
        SetBody(FormRows(1, WithHint(_search, "Shows the repositories whose name or path has every word."), listArea));
        SetInitialFocus(_search);

        _removeButton = AddFooterLeftButton("Remove from list", RemoveSelected);
        AddCancelButton();
        _openButton = AddPrimaryButton("Open", OpenSelected);

        // TextChanged comes later, so Enter right after typing would open a row that the text does not match.
        _search.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
            {
                ShowRows(0);
            }
        };
        // The text box must not move its caret with these keys.
        _search.AddHandler(KeyDownEvent, OnSearchKeyDown, RoutingStrategies.Tunnel);
        _list.SelectionChanged += (_, _) => UpdateButtons();
        // The list handles Enter itself, and then the event does not reach a normal handler.
        _list.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
        _list.DoubleTapped += OnListDoubleTapped;
        ShowRows(0);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        App.FireAndForget(ReadBranchesAsync(), "Read branches");
    }

    private async Task ReadBranchesAsync()
    {
        using var closed = new CancellationTokenSource();
        void Cancel(object? sender, EventArgs e) => closed.Cancel();
        Closed += Cancel;
        try
        {
            await RecentBranchReader.ReadAllAsync(_rows.Select(row => row.Path).ToList(), _readBranch, ShowBranch, closed.Token);
        }
        finally
        {
            Closed -= Cancel;
        }
    }

    private void ShowBranch(string path, string branch)
    {
        _branches[path] = branch;
        if (_showBranch.TryGetValue(path, out var show))
        {
            show(branch);
        }
    }

    private RecentRepositoryRow? SelectedRow => (_list.SelectedItem as ListBoxItem)?.Tag as RecentRepositoryRow;

    private void ShowRows(int selectedIndex)
    {
        var items = RecentRepositoryFilter.Apply(_rows, _search.Text).Select(CreateItem).ToList();
        _list.ItemsSource = items;
        _list.SelectedIndex = Math.Min(selectedIndex, items.Count - 1);
        _emptyText.Text = _rows.Count == 0 ? "No recent repositories yet." : "No repositories match the search.";
        _emptyText.IsVisible = items.Count == 0;
        UpdateButtons();
    }

    private ListBoxItem CreateItem(RecentRepositoryRow row)
    {
        var name = new TextBlock
        {
            Text = row.Name,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Classes = { "body" },
        };
        var open = new TextBlock
        {
            Text = "Open",
            IsVisible = row.IsOpen,
            VerticalAlignment = VerticalAlignment.Center,
            Classes = { "caption", "muted" },
        };
        var branchText = new TextBlock
        {
            IsVisible = false,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Classes = { "caption", "muted" },
        };
        var path = new TextBlock
        {
            Text = row.Path,
            TextTrimming = TextTrimming.PrefixCharacterEllipsis,
            Classes = { "caption", "muted" },
        };
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
            ColumnSpacing = UiTokens.Space(8),
            Margin = new Thickness(0, UiTokens.Space(4)),
            Children = { name, open, branchText, path },
        };
        Grid.SetColumn(open, 1);
        Grid.SetRow(branchText, 1);
        Grid.SetColumnSpan(branchText, 2);
        Grid.SetRow(path, 2);
        Grid.SetColumnSpan(path, 2);
        var item = new ListBoxItem
        {
            Content = grid,
            Tag = row,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        Describe(null);
        _showBranch[row.Path] = Describe;
        if (_branches.TryGetValue(row.Path, out var known))
        {
            Describe(known);
        }

        return item;

        void Describe(string? branch)
        {
            branchText.Text = branch;
            branchText.IsVisible = branch is not null;
            string[] parts = branch is null ? [row.Name, row.Path] : [row.Name, branch, row.Path];
            ToolTip.SetTip(item, string.Join(Environment.NewLine, parts));
            AutomationProperties.SetName(item, string.Join(", ", row.IsOpen ? [.. parts, "open"] : parts));
        }
    }

    private void UpdateButtons() => _openButton.IsEnabled = _removeButton.IsEnabled = SelectedRow is not null;

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        var step = e.Key switch
        {
            Key.Down => 1,
            Key.Up => -1,
            _ => 0,
        };
        if (step == 0 || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        e.Handled = true;
        if (_list.ItemCount > 0)
        {
            _list.SelectedIndex = Math.Clamp(_list.SelectedIndex + step, 0, _list.ItemCount - 1);
            _list.ScrollIntoView(_list.SelectedIndex);
        }
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        if (e.Key == Key.Delete)
        {
            e.Handled = true;
            RemoveSelected();
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OpenSelected();
        }
    }

    private void OnListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null)
        {
            OpenSelected();
        }
    }

    private void OpenSelected()
    {
        if (SelectedRow is { } row)
        {
            Close(row.Path);
        }
    }

    private void RemoveSelected()
    {
        if (SelectedRow is not { } row)
        {
            return;
        }

        var index = _list.SelectedIndex;
        var listHadFocus = _list.IsKeyboardFocusWithin;
        _remove(row.Path);
        _rows.Remove(row);
        ShowRows(index);
        if (_list.SelectedItem is not ListBoxItem next)
        {
            _search.Focus();
        }
        else if (listHadFocus)
        {
            _list.UpdateLayout();
            next.Focus(NavigationMethod.Directional);
        }
    }
}
