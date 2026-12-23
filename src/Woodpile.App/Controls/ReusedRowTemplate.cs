using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.LogicalTree;

namespace Woodpile.App.Controls;

/// <summary>
/// Keeps the view of a row that left the list and gives it to a new row.
/// The list cannot do this itself: ItemsControl clears the content of a container before it reuses the container,
/// and that removes the view.
/// </summary>
/// <remarks>
/// The list is the logical parent of a view, not the ListBoxItem. Each change of the logical parent applies all styles
/// again, and that is about half of the cost of a row. So a style selector with ListBoxItem does not match inside a view.
/// </remarks>
public sealed class ReusedRowTemplate : IRecyclingDataTemplate
{
    private readonly Control _list;
    private readonly IDataTemplate _rowTemplate;
    private readonly Stack<Control> _free = new();

    public ReusedRowTemplate(Control list, IDataTemplate rowTemplate)
    {
        _list = list;
        _rowTemplate = rowTemplate;
        // A free view is not in the tree, so it does not get the new resources.
        list.ResourcesChanged += (_, _) => ReleaseFreeViews();
    }

    public bool Match(object? data) => _rowTemplate.Match(data);

    public Control? Build(object? param) => Build(param, null);

    public Control? Build(object? data, Control? existing)
    {
        var view = existing ?? (_free.TryPop(out var free) ? free : _rowTemplate.Build(data));
        if (view is null)
        {
            return null;
        }

        view.DataContext = data;
        if (view.Parent is null)
        {
            ((ISetLogicalParent)view).SetParent(_list);
            view.PropertyChanged += OnViewPropertyChanged;
        }

        return view;
    }

    private void OnViewPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != Visual.VisualParentProperty || e.NewValue is not null || sender is not Control view)
        {
            return;
        }

        // Avalonia clears the hover through the parents of the element under the pointer.
        // If that element moves to another row, the old row stays highlighted.
        if (view.IsPointerOver)
        {
            Release(view);
        }
        else
        {
            _free.Push(view);
        }
    }

    private void ReleaseFreeViews()
    {
        while (_free.TryPop(out var view))
        {
            Release(view);
        }
    }

    private void Release(Control view)
    {
        view.PropertyChanged -= OnViewPropertyChanged;
        ((ISetLogicalParent)view).SetParent(null);
    }
}
