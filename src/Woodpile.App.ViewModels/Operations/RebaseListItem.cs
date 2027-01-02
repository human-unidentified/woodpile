using System.ComponentModel;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

/// <summary>A line of the rebase list: a row of the plan, or one commit inside an open group.</summary>
/// <param name="Member">The commit inside the group, or null for the row itself.</param>
public sealed record RebaseListItem(int RowIndex, RebaseRow Row, RebaseCommit? Member, bool IsExpanded, DateTimeOffset Now) : IExpandableRow
{
    // The list replaces an item that changes.
    event PropertyChangedEventHandler? INotifyPropertyChanged.PropertyChanged
    {
        add { }
        remove { }
    }

    private RebaseCommit Shown => Member ?? Row.Commits[0];

    public string Key => $"{Row.Commits[0].Sha}/{Member?.Sha}";

    public int Depth => IsMember ? 1 : 0;

    public bool IsMember => Member is not null;

    public bool IsFolder => Row.IsGroup && !IsMember;

    public string ToggleText => IsExpanded ? "Collapse" : "Expand";

    public string ToggleName => $"{ToggleText} {CommitText} {Subject}";

    public string CommitText => IsFolder ? $"[{Row.Commits.Count} commits]" : Shown.ShortSha;

    public string Subject => IsMember ? Shown.Subject : Row.Subject;

    public string Author => Shown.Author;

    public string Date => RelativeDateFormatter.Format(Shown.AuthorDate, Now);

    public bool IsDeleted => Row.IsDeleted;

    public bool IsReworded => Row is { NewMessage: not null, IsDeleted: false } && !IsMember;

    public bool IsPublished => IsFolder ? Row.Commits.Any(commit => commit.IsPublished) : Shown.IsPublished;

    public string Tooltip => $"{CommitText}  {Author}  {Date}\n{(IsMember ? Shown.Message : Row.Message)}";

    public override string ToString() =>
        $"{Subject}, {CommitText}, {Author}, {Date}"
        + $"{(IsDeleted ? ", deleted" : string.Empty)}{(IsReworded ? ", new message" : string.Empty)}{(IsPublished ? ", already pushed" : string.Empty)}";
}
