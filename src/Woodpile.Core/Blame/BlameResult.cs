using Woodpile.Core.Model;

namespace Woodpile.Core.Blame;

public sealed record BlameResult(IReadOnlyList<string> Lines, IReadOnlyList<BlameEntry> Entries);
