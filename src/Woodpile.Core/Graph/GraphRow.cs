namespace Woodpile.Core.Graph;

public sealed record GraphRow(
    int Lane,
    IReadOnlyList<int> ActiveLanes,
    IReadOnlyList<GraphConnection> Connections);
