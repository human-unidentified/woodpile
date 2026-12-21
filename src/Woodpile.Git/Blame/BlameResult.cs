using Woodpile.Git.Model;

namespace Woodpile.Git.Blame;

public sealed record BlameResult(IReadOnlyList<string> Lines, IReadOnlyList<BlameEntry> Entries);
