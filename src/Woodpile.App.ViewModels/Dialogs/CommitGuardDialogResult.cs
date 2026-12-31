using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Dialogs;

/// <param name="Allow">The item that gets no more warnings, or null to commit anyway.</param>
public sealed record CommitGuardDialogResult(CommitGuardFinding? Allow);
