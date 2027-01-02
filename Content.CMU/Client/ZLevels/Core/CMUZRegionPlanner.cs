using System.Numerics;
using Robust.Shared.Maths;

namespace Content.Client.CMU14.ZLevels.Core;

/// <summary>
/// Partition one projected opening mask into disjoint stacks. Each extra traversal
/// must more than halve its parent's actual render pixels, including blur margins
/// and target rounding. Never cut through a mask, even on a rotated camera.
/// </summary>
internal sealed class CMUZRegionPlanner
{
    public const int Capacity = 4;
    private readonly List<Box2>[] _groups = [new(), new(), new(), new()];
    private readonly List<Box2> _suffix = new();
    private readonly CMUZRenderRegion[] _regions = new CMUZRenderRegion[Capacity];
    private readonly List<Box2> _lastOpenings = new();
    private Layout _lastLayout;
    private int _lastCount;

    private readonly record struct Layout(Vector2i Size, float Scale, Matrix3x2 Projection, int Padding, Vector2i Previous);

    public CMUZRenderRegion this[int i] => _regions[i];

    public int Plan(Vector2i size, float scale, Matrix3x2 projection, IReadOnlyList<Box2> openings,
        int padding, Vector2i previousExtent)
    {
        if (openings.Count is < 2 or > 512)
        {
            _lastCount = 0;
            _regions[0] = CMUZRenderRegion.Fit(size, scale, projection, openings, padding, previousExtent);
            return 1;
        }

        // A stationary camera often sees the same mask for many frames. Only
        // geometry is reused here. Each stack still checks its live contents.
        var layout = new Layout(size, scale, projection, padding, previousExtent);
        if (_lastCount > 0 && layout == _lastLayout && SameOpenings(openings))
            return _lastCount;

        _lastCount = 0;
        _lastLayout = layout;
        _lastOpenings.Clear();
        var root = _groups[0];
        root.Clear();
        _suffix.Clear();
        var bounds = default(Box2);
        for (var i = 0; i < openings.Count; i++)
        {
            var opening = openings[i];
            _lastOpenings.Add(opening);
            var box = projection.TransformBox(opening);
            root.Add(box);
            bounds = i == 0 ? box : bounds.Union(box);
            _suffix.Add(default);
        }

        _regions[0] = CMUZRenderRegion.FitBounds(size, scale, bounds, padding, previousExtent);
        var count = 1;
        while (count < Capacity && (count > 1 || _regions[0].Pixels >= 131072))
        {
            // Spend the remaining budget on the largest eligible stack first.
            var next = -1;
            long largest = 65535;
            for (var i = 0; i < count; i++)
            {
                if (_groups[i].Count < 2 || _regions[i].Pixels <= largest)
                    continue;

                next = i;
                largest = _regions[i].Pixels;
            }
            if (next == -1)
                break;

            if (Split(next, count, size, scale, padding))
                count++;
            else
                _groups[next].Clear();
        }
        _lastCount = count;
        return count;
    }

    private bool SameOpenings(IReadOnlyList<Box2> openings)
    {
        if (openings.Count != _lastOpenings.Count)
            return false;
        for (var i = 0; i < openings.Count; i++)
        {
            if (!openings[i].Equals(_lastOpenings[i]))
                return false;
        }
        return true;
    }

    private bool Split(int index, int count, Vector2i size, float scale, int padding)
    {
        var boxes = _groups[index];
        var best = _regions[index].Pixels / 2;
        var axis = -1;
        var cut = 0f;
        for (var direction = 0; direction < 2; direction++)
        {
            if (direction == 0)
                boxes.Sort(static (a, b) => a.Left.CompareTo(b.Left));
            else
                boxes.Sort(static (a, b) => a.Bottom.CompareTo(b.Bottom));

            // Prefix and suffix unions let us price every gap in one scan.
            // The widest gap need not give the cheapest pair of bucketed targets.
            _suffix[boxes.Count - 1] = boxes[^1];
            for (var i = boxes.Count - 2; i > 0; i--)
                _suffix[i] = _suffix[i + 1].Union(boxes[i]);

            var before = boxes[0];
            for (var i = 1; i < boxes.Count; i++)
            {
                var after = _suffix[i];
                var gap = direction == 0 ? after.Left - before.Right : after.Bottom - before.Top;
                if (gap > padding * 2)
                {
                    var a = CMUZRenderRegion.FitBounds(size, scale, before, padding, default);
                    var b = CMUZRenderRegion.FitBounds(size, scale, after, padding, default);
                    var end = a.Origin + a.Extent;
                    if (a.Pixels + b.Pixels < best &&
                        (direction == 0 ? end.X <= b.Origin.X : end.Y <= b.Origin.Y) &&
                        !OverlapsSibling(a, index, count) && !OverlapsSibling(b, index, count))
                    {
                        _regions[index] = a;
                        _regions[count] = b;
                        best = a.Pixels + b.Pixels;
                        axis = direction;
                        cut = direction == 0 ? after.Left : after.Bottom;
                    }
                }
                before = before.Union(boxes[i]);
            }
        }
        if (axis == -1)
            return false;

        var right = _groups[count];
        right.Clear();
        var kept = 0;
        for (var i = 0; i < boxes.Count; i++)
        {
            var box = boxes[i];
            if ((axis == 0 ? box.Left : box.Bottom) >= cut)
                right.Add(box);
            else
                boxes[kept++] = box;
        }
        boxes.RemoveRange(kept, boxes.Count - kept);
        return true;
    }

    private bool OverlapsSibling(CMUZRenderRegion child, int index, int count)
    {
        // Rounding can extend a child past its parent's former boundary.
        var end = child.Origin + child.Extent;
        for (var i = 0; i < count; i++)
        {
            if (i == index)
                continue;
            var other = _regions[i];
            var far = other.Origin + other.Extent;
            if (end.X > other.Origin.X && end.Y > other.Origin.Y &&
                child.Origin.X < far.X && child.Origin.Y < far.Y)
                return true;
        }
        return false;
    }
}
