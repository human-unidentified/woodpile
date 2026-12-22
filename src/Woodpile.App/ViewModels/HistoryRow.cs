using Woodpile.Git.Graph;

namespace Woodpile.App.ViewModels;

public sealed record HistoryRow(
    string Subject,
    string Author,
    string Date,
    string Sha,
    string ShortSha,
    GraphRow? Graph,
    bool IsHead,
    IReadOnlyList<RefBadge> Labels,
    HistoryColumnWidths Columns,
    IReadOnlyList<string> Parents,
    bool IsUnpushed = false);
