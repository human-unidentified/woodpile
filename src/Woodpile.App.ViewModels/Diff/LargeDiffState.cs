using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

/// <summary>The size limit of one diff pane, its notice and "Show anyway".</summary>
public sealed partial class LargeDiffState : ViewModelBase
{
    public const string Message = "This diff is too large to show (more than 4 MB).";

    public const string SomeMessage = "Large diffs are not shown.";

    public const string RestNotShownMessage = "Any files after this one are not shown.";

    private string? _key;
    private Action? _reload;
    private bool _showsAll;

    [ObservableProperty]
    private string? _notice;

    /// <summary>The most patch bytes of one file in the next read, or null after "Show anyway".</summary>
    public int? Limit => _showsAll ? null : DiffParser.MaxFileDiffBytes;

    /// <summary>Call before each read. "Show anyway" holds only while the key stays the same.</summary>
    /// <param name="reload">Reads the same diff again.</param>
    public void Begin(string key, Action reload)
    {
        _reload = reload;
        if (!string.Equals(key, _key, StringComparison.Ordinal))
        {
            _key = key;
            _showsAll = false;
            Notice = null;
        }
    }

    public static bool IsLargeLine(DiffLine line) => line is { Kind: DiffLineKind.Message, Text: Message };

    /// <summary>The budget of a diff that has a time limit and, without "Show anyway", size limits.</summary>
    public static PatchReadBudget CreateBudget(bool showsAll) => showsAll
        ? new PatchReadBudget(long.MaxValue, int.MaxValue)
        : new PatchReadBudget(maxFileBytes: DiffParser.MaxFileDiffBytes);

    [RelayCommand]
    private void ShowAnyway()
    {
        if (_reload is null)
        {
            return;
        }

        _showsAll = true;
        Notice = null;
        _reload();
    }
}
