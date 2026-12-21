using Woodpile.Core.Model;

namespace Woodpile.App.ViewModels;

public sealed record BlameResult(IReadOnlyList<string> Lines, IReadOnlyList<BlameEntry> Entries);
