using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels.Syntax;

public sealed record SyntaxRepository(string Path, GitRunner Runner);
