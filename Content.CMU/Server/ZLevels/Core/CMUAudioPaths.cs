using System.Numerics;

namespace Content.Server.CMU14.ZLevels.Core;

/// <summary>
/// Minimum horizontal travel to each opening on one deck. Vertical travel is
/// fixed for the whole deck and already deducted from the search budget.
/// </summary>
internal sealed class CMUAudioPaths
{
    internal readonly record struct Path(Vector2 Position, float Travel);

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
    public int Count => _paths.Count;

    public void Clear()
    {
        _paths.Clear();
        _aligned.Clear();
        _bounds.Clear();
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
        if (_bounds.Count != 0 && _bounds[node].LowerBound(target) > distance)
            return;

        if (end - start > LeafSize)
        {
            var mid = (start + end) / 2;
            var left = 2 * node + 1;
            var right = left + 1;
            if (_bounds[left].LowerBound(target) <= _bounds[right].LowerBound(target))
            {
                Search(start, mid, left, target, ref exit, ref distance);
                Search(mid, end, right, target, ref exit, ref distance);
            }
            else
            {
                Search(mid, end, right, target, ref exit, ref distance);
                Search(start, mid, left, target, ref exit, ref distance);
            }
            return;
        }

        for (var i = start; i < end; i++)
        {
            var path = _paths[i];
            var total = path.Travel + Vector2.Distance(path.Position, target);
            if (total > distance || total == distance && path.Travel >= exit.Travel)
                continue;

            exit = path;
            distance = total;
        }
    }
}
