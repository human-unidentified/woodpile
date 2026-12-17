namespace Woodpile.Core.Graph;

public sealed record GraphRow(
    int Lane,
    IReadOnlyList<int> ActiveLanes,
    IReadOnlyList<GraphConnection> Connections,
    IReadOnlyList<int> TopLanes,
    IReadOnlyList<int> BottomLanes);
