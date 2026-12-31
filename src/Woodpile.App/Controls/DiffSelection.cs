using System.Text;
using Woodpile.Git.Model;

namespace Woodpile.App.Controls;

internal sealed class DiffSelection
{
    private readonly SortedSet<int> _selected = [];

    public int Anchor { get; private set; } = -1;

    public int Caret { get; private set; } = -1;

    public int Count => _selected.Count;

    public IReadOnlyList<int> Indexes => _selected.ToList();

    public bool Contains(int index) => _selected.Contains(index);

    public void Clear()
    {
        _selected.Clear();
        Anchor = -1;
        Caret = -1;
    }

    public void SetSingle(int index)
    {
        _selected.Clear();
        _selected.Add(index);
        Anchor = index;
        Caret = index;
    }

    public void Toggle(int index)
    {
        if (!_selected.Remove(index))
        {
            _selected.Add(index);
        }

        Anchor = index;
        Caret = index;
    }

    public void SetRange(int anchor, int target)
    {
        var start = Math.Min(anchor, target);
        var end = Math.Max(anchor, target);
        _selected.Clear();
        for (var index = start; index <= end; index++)
        {
            _selected.Add(index);
        }

        Anchor = anchor;
        Caret = target;
    }

    public void SelectAll(int count)
    {
        _selected.Clear();
        for (var index = 0; index < count; index++)
        {
            _selected.Add(index);
        }

        Anchor = count > 0 ? 0 : -1;
        Caret = count > 0 ? count - 1 : -1;
    }

    public static string BuildCopyText(IReadOnlyList<DiffLine> lines, IReadOnlyList<int> indexes)
    {
        var text = new StringBuilder();
        var first = true;
        foreach (var index in indexes)
        {
            if (index < 0 || index >= lines.Count || lines[index].Kind == DiffLineKind.FileHeader)
            {
                continue;
            }

            if (!first)
            {
                text.Append('\n');
            }

            first = false;
            var line = lines[index];
            switch (line.Kind)
            {
                case DiffLineKind.Added:
                    text.Append('+');
                    break;
                case DiffLineKind.Removed:
                    text.Append('-');
                    break;
                case DiffLineKind.Context:
                    text.Append(' ');
                    break;
            }

            text.Append(line.Text.Replace("\r", string.Empty));
        }

        return text.ToString();
    }
}
