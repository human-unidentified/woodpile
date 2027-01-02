using Woodpile.App.ViewModels.Flows;
using Woodpile.App.ViewModels.Syntax;

namespace Woodpile.App.ViewModels;

/// <summary>The shared services and the addressed action that a Browse files window needs.</summary>
public sealed record RepoBrowserDependencies(
    IUiDispatcher Ui,
    SyntaxService Syntax,
    DiffDisplayViewModel Diff,
    Func<Task>? OptimizeAsync = null,
    bool HistoryFirstParent = false,
    Action<bool>? SaveHistoryFirstParent = null,
    FileActionsFlow? FileActions = null,
    string EditorCommand = "",
    Action<string>? ReportStatus = null,
    bool SupportsLastModified = false);
