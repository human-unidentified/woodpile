namespace Woodpile.Git.Model;

/// <param name="Text">The text of the todo file of git.</param>
/// <param name="MessageFiles">The files that the todo reads. They must stay until the rebase ends.</param>
public sealed record RebaseTodo(string Text, IReadOnlyList<(string Path, string Text)> MessageFiles);
