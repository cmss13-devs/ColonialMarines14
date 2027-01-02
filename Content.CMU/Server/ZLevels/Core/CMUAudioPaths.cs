using System.Numerics;

namespace Content.Server.CMU14.ZLevels.Core;

/// <summary>
/// Minimum horizontal travel to each opening on one deck. Vertical travel is
/// fixed for the whole deck and already deducted from the search budget.
/// </summary>
internal sealed class CMUAudioPaths
{
    internal readonly record struct Path(Vector2 Position, float Travel, bool Pending = false);

    // The opening cache emits tiles together by chunk. Bound consecutive
    // groups in that order so building the search tree takes linear time.
    private readonly record struct Bounds(Vector2 Min, Vector2 Max, float Travel)
    {
        public Bounds Include(Bounds other) => new(Vector2.Min(Min, other.Min),
            Vector2.Max(Max, other.Max), MathF.Min(Travel, other.Travel));

        public float LowerBound(Vector2 target)
            => Travel + Vector2.Distance(target, Vector2.Clamp(target, Min, Max));
    }

    private const int LeafSize = 12;
    private readonly Dictionary<Vector2, float> _aligned = new();
    private readonly List<Path> _paths = new();
    private readonly List<Bounds> _bounds = new();
    private CMUAudioPaths? _previous;
    private float _budget;
    public int Count => _paths.Count;

    public void Clear()
    {
        _previous = null;
        _paths.Clear();
        _aligned.Clear();
        _bounds.Clear();
    }

    // The final deck has no downstream openings. Skip the coordinate index
    // and use direct distances as lower bounds until an exit can win a query.
    public void PrepareExits(CMUAudioPaths? previous, float budget)
    {
        _previous = previous;
        _budget = budget;
    }

    public void AddExit(Vector2 position, float direct)
    {
        _paths.Add(new Path(position, direct, _previous != null));
    }

    public void Add(Vector2 position, float travel)
    {
        // Overlapping grids can contribute the same centre. Its minimum cost
        // from the previous deck is independent of the grid that supplied it.
        if (_aligned.TryAdd(position, travel))
        {
            _paths.Add(new Path(position, travel));
            _bounds.Clear();
        }
    }

    public bool TryTravelTo(Vector2 next, float budget, out float travel)
    {
        // If the exact same opening was available on the previous deck, a
        // detour through a different one cannot shorten the path to this point.
        if (_aligned.TryGetValue(next, out travel))
            return travel <= budget;

        return TryBest(next, budget, out _, out travel);
    }

    public bool TryBest(Vector2 target, float budget, out Path exit, out float distance)
    {
        exit = new Path(default, float.PositiveInfinity);
        distance = budget;
        if (_paths.Count > LeafSize && _bounds.Count == 0)
            Build(0, _paths.Count, 0);

        if (_bounds.Count == 0 || _bounds[0].LowerBound(target) <= distance)
            Search(0, _paths.Count, 0, target, ref exit, ref distance);
        return float.IsFinite(exit.Travel);
    }

    private Bounds Build(int start, int end, int node)
    {
        while (_bounds.Count <= node)
            _bounds.Add(default);

        var first = _paths[start];
        var bounds = new Bounds(first.Position, first.Position, first.Travel);
        if (end - start <= LeafSize)
        {
            for (var i = start + 1; i < end; i++)
            {
                var path = _paths[i];
                bounds = bounds.Include(new Bounds(path.Position, path.Position, path.Travel));
            }
        }
        else
        {
            var mid = (start + end) / 2;
            bounds = Build(start, mid, 2 * node + 1).Include(Build(mid, end, 2 * node + 2));
        }

        _bounds[node] = bounds;
        return bounds;
    }

    private void Search(int start, int end, int node, Vector2 target, ref Path exit, ref float distance)
    {
        // No point in this group can beat its shortest prefix plus the straight
        // distance to the group's box. Visit the more promising half first.
        if (end - start > LeafSize)
        {
            var mid = (start + end) / 2;
            var left = 2 * node + 1;
            var right = left + 1;
            var a = _bounds[left].LowerBound(target);
            var b = _bounds[right].LowerBound(target);
            if (a <= b)
            {
                if (a <= distance)
                    Search(start, mid, left, target, ref exit, ref distance);
                if (b <= distance)
                    Search(mid, end, right, target, ref exit, ref distance);
            }
            else
            {
                if (b <= distance)
                    Search(mid, end, right, target, ref exit, ref distance);
                if (a <= distance)
                    Search(start, mid, left, target, ref exit, ref distance);
            }
            return;
        }

        for (var i = start; i < end; i++)
        {
            var path = _paths[i];
            if (path.Travel > distance)
                continue;
            var lastLeg = Vector2.Distance(path.Position, target);
            if (path.Pending)
            {
                if (path.Travel + lastLeg > distance)
                    continue;

                // Resolve at most once for all listeners. Always use the full
                // deck budget here, since a later listener can be closer.
                var cost = _previous!.TryTravelTo(path.Position, _budget, out var travel)
                    ? travel
                    : float.PositiveInfinity;
                _paths[i] = path = new Path(path.Position, cost);
            }

            var total = path.Travel + lastLeg;
            if (total > distance || total == distance && path.Travel >= exit.Travel)
                continue;

            exit = path;
            distance = total;
        }
    }
}
