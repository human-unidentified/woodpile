using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

/// <summary>Reads a diff with the ignore options, and tells when they hide all changes of a file.</summary>
internal static class WhitespaceDiff
{
    public const string HiddenNotice = "Only whitespace changes. They are hidden.";

    public const string ModeAndHiddenNotice = "The file mode changed. Whitespace changes are hidden.";

    public const string SomeHiddenNotice = "Some files have only whitespace changes. They are hidden.";

    /// <summary>git can leave out such a file, or show it with no lines. A binary file has its own text.</summary>
    public static bool CanHide(DiffFile? visible) => visible is null || (visible.Hunks.Count == 0 && !visible.IsBinary && !visible.IsTooLarge);

    public static bool Hides(DiffFile? visible, DiffFile? exact) => CanHide(visible) && exact is not null && HasChanges(exact);

    /// <summary>The diff of one path. When <c>Hidden</c> is true, its lines must not show.</summary>
    public static async Task<(IReadOnlyList<DiffFile> Files, bool Hidden)> ReadAsync(
        DiffWhitespace whitespace,
        Func<DiffWhitespace, Task<IReadOnlyList<DiffFile>>> read)
    {
        var visible = await read(whitespace);
        if (whitespace == DiffWhitespace.Exact || !visible.All(CanHide))
        {
            return (visible, false);
        }

        var exact = await read(DiffWhitespace.Exact);
        var hidden = exact.Any(HasChanges);
        return (visible.Count > 0 ? visible : exact, hidden);
    }

    private static bool HasChanges(DiffFile file) => file.Hunks.Count > 0 || file.IsTooLarge;

    public static DiffLine RenamedLine(string oldPath, bool hidden) => new(
        DiffLineKind.Context,
        null,
        null,
        hidden
            ? $"Renamed from {DisplayText.EscapeForDisplay(oldPath)}."
            : $"Renamed from {DisplayText.EscapeForDisplay(oldPath)}. No content changes.");

    public static string NoticeFor(DiffFile? visible) =>
        visible is { ChangesMode: true } ? ModeAndHiddenNotice : HiddenNotice;

    public static DiffLine HiddenLine(DiffFile? visible) => new(DiffLineKind.Message, null, null, NoticeFor(visible));

    public static bool IsHiddenLine(DiffLine line) =>
        line.Kind == DiffLineKind.Message && line.Text is HiddenNotice or ModeAndHiddenNotice;
}
