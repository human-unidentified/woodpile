using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;

namespace Woodpile.WindowTests.Fixtures;

/// <summary>One tree list as the user sees it: the rows, the selected rows and the row with the focus.</summary>
internal sealed class TreeListView
{
    private readonly WindowDriver _driver;
    private readonly ListBox _list;
    private readonly TreeKind _kind;

    private TreeListView(WindowDriver driver, ListBox list, TreeKind kind)
    {
        _driver = driver;
        _list = list;
        _kind = kind;
    }

    /// <summary>One line for each row: the indent, "v" or ">" for an open or a closed folder, and the name.</summary>
    public string Rows => string.Join('\n', _list.Items.Select(Line));

    public string Selected => string.Join(',', _list.SelectedItems!.Cast<object>().Select(NameOf));

    public string Focused =>
        WindowDriver.WindowOf(_list).FocusManager!.GetFocusedElement() is ListBoxItem { DataContext: { } row } item
        && item.FindAncestorOfType<ListBox>() == _list
            ? NameOf(row)
            : "none";

    public string State => $"{Rows}\nselected: {Selected}, focus: {Focused}";

    public int CreatedRows => _list.GetRealizedContainers().Count();

    public int Count => _list.ItemCount;

    public static async Task<TreeListView> OpenAsync(WindowDriver driver, TempRepo repo, TreeKind kind)
    {
        var tab = await driver.OpenAsync(repo, commits: 1);
        if (kind is TreeKind.Unstaged or TreeKind.Staged)
        {
            driver.Press(PhysicalKey.G, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            await driver.WaitForAsync(() => tab.IsChangesView);
        }

        var list = kind switch
        {
            TreeKind.Unstaged => driver.Find<ListBox>("UnstagedChangesList"),
            TreeKind.Staged => driver.Find<ListBox>("StagedChangesList"),
            TreeKind.CommitFiles => driver.Find<ListBox>("CommitFilesList"),
            TreeKind.Branches => driver.Find<ListBox>("LocalBranchesList"),
            _ => await OpenBrowserAsync(driver),
        };
        var tree = new TreeListView(driver, list, kind);
        await driver.WaitForAsync(() => list.GetRealizedContainers().Any(), () => tree.State);
        return tree;
    }

    /// <summary>Opens each closed folder with its chevron.</summary>
    public async Task OpenAllFoldersAsync()
    {
        while (_list.Items.FirstOrDefault(row => IsExpanded(row!) == false) is { } closed)
        {
            WindowDriver.Click(ChevronOf(closed));
            await _driver.WaitForAsync(() => IsExpanded(closed) == true, () => State);
        }

        WindowDriver.WindowOf(_list).UpdateLayout();
    }

    public void Click(string name, MouseButton button = MouseButton.Left, int times = 1) =>
        ClickApart(ContainerOf(RowOf(name)), button, times);

    public void ClickChevron(string name, int times = 1) => ClickApart(ChevronOf(RowOf(name)), MouseButton.Left, times);

    public void Press(PhysicalKey key) => WindowDriver.Press(WindowDriver.WindowOf(_list), key);

    /// <summary>Presses the key, and tells if the list handled it before the row with the focus got it.</summary>
    public bool PressIsHandled(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var window = WindowDriver.WindowOf(_list);
        var focused = (Control)window.FocusManager!.GetFocusedElement()!;
        bool? handled = null;
        void OnKeyDown(object? sender, KeyEventArgs e) => handled = e.Handled;

        focused.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        WindowDriver.Press(window, key, modifiers);
        focused.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
        return handled ?? throw new InvalidOperationException($"{key} did not reach {focused}.");
    }

    /// <summary>The resource name of the icon that the chevron shows.</summary>
    public string VisibleChevronIcon(string name)
    {
        var icon = ChevronOf(RowOf(name)).GetVisualDescendants().OfType<StrokeIcon>().Single(icon => icon.IsEffectivelyVisible);
        return new[] { "IconChevronDown", "IconChevronRight" }.Single(key => icon.Data == Avalonia.Application.Current!.FindResource(key));
    }

    public async Task ClickMenuItemAsync(string header)
    {
        await _driver.WaitForAsync(() => FindMenuItem(header) is { Bounds.Width: > 0 });
        WindowDriver.Click(FindMenuItem(header)!);
    }

    /// <summary>Waits for the rows, and for one row with the selection and the focus.</summary>
    public Task WaitForAsync(string rows, string current) =>
        // In Browse files a key moves the selection only. The focus stays on its row.
        WaitForAsync(rows, current, _kind == TreeKind.BrowseFiles ? null : current);

    public Task WaitForAsync(string rows, string selected, string? focused) =>
        _driver.WaitForAsync(
            () => Rows == rows && Selected == selected && (focused is null || Focused == focused),
            () => $"\n{State}\nexpected:\n{rows}\nselected: {selected}, focus: {focused}\n");

    private static async Task<ListBox> OpenBrowserAsync(WindowDriver driver)
    {
        driver.Press(PhysicalKey.E, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
        RepoBrowserWindow? browser = null;
        await driver.WaitForAsync(() => (browser = FindBrowser()) is { IsActive: true });
        return browser!.FindControl<ListBox>("TreeList")!;
    }

    private static RepoBrowserWindow? FindBrowser() =>
        Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.Windows.OfType<RepoBrowserWindow>().SingleOrDefault()
            : null;

    private MenuItem? FindMenuItem(string header) =>
        WindowDriver.WindowOf(_list).GetVisualDescendants().OfType<MenuItem>().SingleOrDefault(item => item.Header as string == header);

    // Two calls for the same row must not become a double-click. A press at another place ends the click count.
    private static void ClickApart(Control control, MouseButton button, int times)
    {
        var window = WindowDriver.WindowOf(control);
        window.MouseDown(default, MouseButton.Middle);
        window.MouseUp(default, MouseButton.Middle);
        WindowDriver.Click(control, button, times);
    }

    private object RowOf(string name) => _list.Items.Single(row => NameOf(row!) == name)!;

    // The list of commit files has room for two rows only.
    private Control ContainerOf(object row)
    {
        _list.ScrollIntoView(row);
        _list.UpdateLayout();
        return _list.ContainerFromItem(row) ?? throw new InvalidOperationException($"{row} is not in view.");
    }

    private Button ChevronOf(object row) =>
        ContainerOf(row).GetVisualDescendants().OfType<Button>().Single(button => button.Classes.Contains("chevron"));

    private static string Line(object? row)
    {
        var sign = IsExpanded(row!) switch { true => "v ", false => "> ", null => "" };
        return new string(' ', 2 * DepthOf(row!)) + sign + NameOf(row!);
    }

    private static int DepthOf(object row) => row is RepoTreeRow file ? file.Depth : ((ITreeRow)row).Depth;

    private static string NameOf(object row) => row switch
    {
        FileFolderRow folder => folder.Label,
        IFileRow file => file.Text,
        SidebarFolderRow folder => folder.Label,
        BranchItem branch => branch.Label,
        RepoTreeRow entry => entry.Name,
        _ => throw new InvalidOperationException($"Unknown row {row}."),
    };

    private static bool? IsExpanded(object row) => row switch
    {
        FileFolderRow folder => folder.IsExpanded,
        SidebarFolderRow folder => folder.IsExpanded,
        RepoTreeRow { IsFolder: true } folder => folder.IsExpanded,
        _ => null,
    };
}
