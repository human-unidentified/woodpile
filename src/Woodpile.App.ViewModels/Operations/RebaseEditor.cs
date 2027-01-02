using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

/// <summary>The rebase plan that the user edits. The newest row is the first one.</summary>
public sealed class RebaseEditor
{
    private readonly RebaseRange _range;
    private readonly List<string> _originalOrder;
    private List<RebaseRow> _rows;

    public RebaseEditor(RebaseRange range)
    {
        _range = range;
        _originalOrder = range.Commits.Reverse().Select(commit => commit.Sha).ToList();
        _rows = CreateRows();
    }

    public IReadOnlyList<RebaseRow> Rows => _rows;

    public bool HasChanges => MovedCount + SquashedCount + DeletedCount + RewordedCount > 0;

    public string Summary
    {
        get
        {
            var parts = new[]
            {
                (Count: MovedCount, Text: "moved"),
                (Count: SquashedCount, Text: "squashed"),
                (Count: DeletedCount, Text: "deleted"),
                (Count: RewordedCount, Text: "reworded"),
            };
            return HasChanges
                ? string.Join(" · ", parts.Where(part => part.Count > 0).Select(part => $"{part.Count} {part.Text}"))
                : "No changes";
        }
    }

    public string? Error => RebaseTodoWriter.Validate(ToPlan(), _originalOrder);

    public IReadOnlyList<RebaseCommit> DeletedCommits =>
        _rows.Where(row => row.IsDeleted).SelectMany(row => row.Commits.Reverse()).ToList();

    private int SquashedCount => _rows.Where(row => !row.IsDeleted).Sum(row => row.Commits.Count - 1);

    private int DeletedCount => _rows.Where(row => row.IsDeleted).Sum(row => row.Commits.Count);

    private int RewordedCount => _rows.Count(row => row is { IsDeleted: false, IsGroup: false, NewMessage: not null });

    // The commits that are not in the longest part that kept its order.
    private int MovedCount
    {
        get
        {
            var places = _originalOrder.Select((sha, index) => (sha, index)).ToDictionary(item => item.sha, item => item.index, StringComparer.Ordinal);
            var kept = 0;
            var tails = new List<int>();
            foreach (var commit in _rows.AsEnumerable().Reverse().Where(row => !row.IsDeleted).SelectMany(row => row.Commits))
            {
                kept++;
                var place = places[commit.Sha];
                var at = tails.BinarySearch(place);
                at = at < 0 ? ~at : at;
                if (at == tails.Count)
                {
                    tails.Add(place);
                }
                else
                {
                    tails[at] = place;
                }
            }

            return kept - tails.Count;
        }
    }

    public void Reset() => _rows = CreateRows();

    public bool CanMove(int index, int offset) =>
        index >= 0 && index < _rows.Count && index + offset >= 0 && index + offset < _rows.Count;

    public void Move(int index, int offset)
    {
        var row = _rows[index];
        _rows.RemoveAt(index);
        _rows.Insert(index + offset, row);
    }

    /// <returns>Why the row cannot go into the older row below it, or null.</returns>
    public string? SquashBlockedReason(int index) =>
        _rows[index].IsDeleted ? "The commit is deleted. Restore it first."
        : index == _rows.Count - 1 ? "The oldest commit has no previous commit to squash with."
        : _rows[index + 1].IsDeleted ? "The previous commit is deleted. Restore it or move this commit."
        : null;

    public void Squash(int index)
    {
        var newer = _rows[index];
        var older = _rows[index + 1];
        _rows[index + 1] = new RebaseRow([.. older.Commits, .. newer.Commits], $"{older.Message.TrimEnd()}\n\n{newer.Message.TrimEnd()}");
        _rows.RemoveAt(index);
    }

    public void ToggleDeleted(int index) => _rows[index] = _rows[index] with { IsDeleted = !_rows[index].IsDeleted };

    public void SetMessage(int index, string message)
    {
        var row = _rows[index];
        var text = message.ReplaceLineEndings("\n").TrimEnd();
        var unchanged = !row.IsGroup && text == row.Commits[0].Message.ReplaceLineEndings("\n").TrimEnd();
        _rows[index] = row with { NewMessage = unchanged ? null : text };
    }

    public RebasePlan ToPlan()
    {
        var steps = new List<RebaseStep>();
        foreach (var row in _rows.AsEnumerable().Reverse())
        {
            for (var i = 0; i < row.Commits.Count; i++)
            {
                var action = row.IsDeleted ? RebaseAction.Drop : i == 0 ? RebaseAction.Pick : RebaseAction.Fixup;
                var message = !row.IsDeleted && i == row.Commits.Count - 1 ? row.NewMessage : null;
                steps.Add(new RebaseStep(row.Commits[i].Sha, action, message));
            }
        }

        return new RebasePlan(_range.BaseSha, steps);
    }

    /// <summary>True when the commits of the row still follow each other, so one diff shows them all.</summary>
    public bool IsOneDiff(RebaseRow row)
    {
        var first = _originalOrder.IndexOf(row.Commits[0].Sha);
        return row.Commits[0].Parents.Count > 0
            && row.Commits.Select((commit, index) => _originalOrder[Math.Min(first + index, _originalOrder.Count - 1)] == commit.Sha).All(same => same);
    }

    private List<RebaseRow> CreateRows() => _range.Commits.Select(commit => new RebaseRow([commit])).ToList();
}
