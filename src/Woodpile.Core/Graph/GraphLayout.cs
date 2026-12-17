using Woodpile.Core.Model;

namespace Woodpile.Core.Graph;

public sealed class GraphLayout
{
    private readonly List<string?> _lanes = new();

    public GraphRow AddCommit(Commit commit)
    {
        var topActive = new HashSet<int>();
        for (var lane = 0; lane < _lanes.Count; lane++)
        {
            if (_lanes[lane] is not null)
            {
                topActive.Add(lane);
            }
        }

        var matchingLanes = new List<int>();
        for (var lane = 0; lane < _lanes.Count; lane++)
        {
            if (string.Equals(_lanes[lane], commit.Sha, StringComparison.Ordinal))
            {
                matchingLanes.Add(lane);
            }
        }

        int commitLane;
        if (matchingLanes.Count > 0)
        {
            commitLane = matchingLanes[0];
        }
        else
        {
            var freeLane = _lanes.IndexOf(null);
            if (freeLane >= 0)
            {
                commitLane = freeLane;
            }
            else
            {
                commitLane = _lanes.Count;
                _lanes.Add(null);
            }
        }

        var connections = new List<GraphConnection>();
        for (var i = 1; i < matchingLanes.Count; i++)
        {
            var mergedLane = matchingLanes[i];
            _lanes[mergedLane] = null;
            connections.Add(new GraphConnection(mergedLane, commitLane));
        }

        _lanes[commitLane] = null;

        if (commit.Parents.Count > 0)
        {
            _lanes[commitLane] = commit.Parents[0];

            for (var i = 1; i < commit.Parents.Count; i++)
            {
                var parent = commit.Parents[i];
                var existingLane = -1;
                for (var lane = 0; lane < _lanes.Count; lane++)
                {
                    if (lane != commitLane && string.Equals(_lanes[lane], parent, StringComparison.Ordinal))
                    {
                        existingLane = lane;
                        break;
                    }
                }

                if (existingLane >= 0)
                {
                    connections.Add(new GraphConnection(commitLane, existingLane));
                }
                else
                {
                    var freeLane = _lanes.IndexOf(null);
                    if (freeLane < 0)
                    {
                        freeLane = _lanes.Count;
                        _lanes.Add(null);
                    }

                    _lanes[freeLane] = parent;
                    connections.Add(new GraphConnection(commitLane, freeLane));
                }
            }
        }

        var active = new SortedSet<int>(topActive) { commitLane };
        var bottomLanes = new SortedSet<int>();
        for (var lane = 0; lane < _lanes.Count; lane++)
        {
            if (_lanes[lane] is not null)
            {
                active.Add(lane);
                bottomLanes.Add(lane);
            }
        }

        return new GraphRow(
            commitLane,
            active.ToArray(),
            connections.ToArray(),
            topActive.Order().ToArray(),
            bottomLanes.ToArray());
    }

    public IEnumerable<GraphRow> Build(IEnumerable<Commit> commits)
    {
        foreach (var commit in commits)
        {
            yield return AddCommit(commit);
        }
    }
}
