using Woodpile.Core.Model;

namespace Woodpile.App.ViewModels;

public sealed record CommitFileItem(string Path, string Label, FileChangeStatus Status);
