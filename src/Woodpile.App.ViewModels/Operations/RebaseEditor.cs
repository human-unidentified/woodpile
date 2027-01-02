using System.Collections.Immutable;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

/// <summary>The rebase plan that the user edits. The newest row is the first one.</summary>
public sealed class RebaseEditor
{
    private readonly RebaseRange _range;
    private readonly List<string> _originalOrder;
    private readonly Stack<(List<RebaseRow> Rows, ImmutableDictionary<string, string> Messages)> _undo = new();
    private List<RebaseRow> _rows;

    // The new messages of single commits. A commit gets its message back when it leaves a group.
    private ImmutableDictionary<string, string> _messages = ImmutableDictionary<string, string>.Empty;

    public RebaseEditor(RebaseRange range)
    {
        _range = range;
        _originalOrder = range.Commits.Reverse().Select(commit => commit.Sha).ToList();
        _rows = CreateRows();
    }

    public IReadOnlyList<RebaseRow> Rows => _rows;

    public bool HasChanges => MovedCount + SquashedCount + DeletedCount + RewordedCount > 0;

    public bool CanUndo => _undo.Count > 0;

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

    public void Reset()
    {
        SaveStep();
        _rows = CreateRows();
        _messages = ImmutableDictionary<string, string>.Empty;
    }

    public void Undo()
    {
        if (_undo.TryPop(out var state))
        {
            (_rows, _messages) = state;
        }
    }

    public bool CanMove(int index, int offset) =>
        index >= 0 && index < _rows.Count && index + offset >= 0 && index + offset < _rows.Count;

    public void Move(int index, int offset)
    {
        SaveStep();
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

    /// <param name="slot">The place between the rows before the move, from 0 to the number of rows.</param>
    /// <returns>The new row of the moved one.</returns>
    public int MoveTo(int index, int slot)
    {
        SaveStep();
        var row = _rows[index];
        _rows.RemoveAt(index);
        var target = slot > index ? slot - 1 : slot;
        _rows.Insert(target, row);
        return target;
    }

    /// <returns>The row of the group.</returns>
    public int SquashInto(int index, int into)
    {
        SaveStep();
        return Merge(index, into);
    }

    /// <returns>The row of the commit that left the group.</returns>
    public int TakeOutTo(int index, string sha, int slot)
    {
        SaveStep();
        return TakeOutCore(index, sha, slot);
    }

    /// <returns>The row of the group that got the commit.</returns>
    public int SquashMemberInto(int index, string sha, int into)
    {
        SaveStep();
        TakeOutCore(index, sha, index);
        return Merge(index, into > index ? into + 1 : into);
    }

    public void Squash(int index)
    {
        SaveStep();
        Merge(index, index + 1);
    }

    public void ToggleDeleted(int index)
    {
        SaveStep();
        _rows[index] = _rows[index] with { IsDeleted = !_rows[index].IsDeleted };
    }

    /// <returns>The row of the commit that left the group.</returns>
    public int TakeOut(int index, string sha)
    {
        SaveStep();
        // The oldest commit goes below the group, the others above it.
        return TakeOutCore(index, sha, _rows[index].Commits[0].Sha == sha ? index + 1 : index);
    }

    /// <returns>The row of the newest commit of the group.</returns>
    public int Ungroup(int index)
    {
        SaveStep();
        var group = _rows[index];
        _rows.RemoveAt(index);
        _rows.InsertRange(index, group.Commits.Reverse().Select(commit => CreateSingle(commit, group.IsDeleted)));
        return index;
    }

    public void SetMessage(int index, string message)
    {
        var row = _rows[index];
        var text = message.ReplaceLineEndings("\n").TrimEnd();
        var unchanged = !row.IsGroup && text == row.Commits[0].Message.ReplaceLineEndings("\n").TrimEnd();
        var newMessage = unchanged ? null : text;
        if (row.IsGroup ? text == row.Message.ReplaceLineEndings("\n").TrimEnd() : newMessage == row.NewMessage)
        {
            return;
        }

        SaveStep();
        _rows[index] = row with { NewMessage = newMessage };
        if (!row.IsGroup)
        {
            var sha = row.Commits[0].Sha;
            _messages = newMessage is null ? _messages.Remove(sha) : _messages.SetItem(sha, newMessage);
        }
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

    private void SaveStep() => _undo.Push(([.. _rows], _messages));

    // The row below is the older one. Its commits and its message go first.
    private int Merge(int index, int into)
    {
        var (newer, older) = index < into ? (_rows[index], _rows[into]) : (_rows[into], _rows[index]);
        _rows[into] = new RebaseRow([.. older.Commits, .. newer.Commits], JoinMessages([older.Message, newer.Message]));
        _rows.RemoveAt(index);
        return index < into ? into - 1 : into;
    }

    // The group keeps at least one commit, so the other rows do not change their places before the insert.
    private int TakeOutCore(int index, string sha, int slot)
    {
        var row = _rows[index];
        var taken = row.Commits.First(commit => commit.Sha == sha);
        var rest = row.Commits.Where(commit => commit.Sha != sha).ToList();
        var hasOwnText = HasOwnText(row);
        // The text of the user stays with the commit that is left alone, also if it joins a group again.
        if (rest.Count == 1 && hasOwnText)
        {
            _messages = _messages.SetItem(rest[0].Sha, row.Message);
        }

        _rows[index] = rest.Count == 1 ? CreateSingle(rest[0], row.IsDeleted)
            : row with { Commits = rest, NewMessage = hasOwnText ? row.NewMessage : JoinMessages(rest) };
        _rows.Insert(slot, CreateSingle(taken, row.IsDeleted));
        return slot;
    }

    private RebaseRow CreateSingle(RebaseCommit commit, bool isDeleted) =>
        new([commit], _messages.GetValueOrDefault(commit.Sha), isDeleted);

    private bool HasOwnText(RebaseRow group) =>
        group.Message.ReplaceLineEndings("\n").TrimEnd() != JoinMessages(group.Commits);

    private string JoinMessages(IEnumerable<RebaseCommit> commits) =>
        JoinMessages(commits.Select(commit => _messages.GetValueOrDefault(commit.Sha, commit.Message)));

    private static string JoinMessages(IEnumerable<string> messages) =>
        string.Join("\n\n", messages.Select(message => message.ReplaceLineEndings("\n").TrimEnd()).Where(message => message.Length > 0));

    private List<RebaseRow> CreateRows() => _range.Commits.Select(commit => new RebaseRow([commit])).ToList();
}
