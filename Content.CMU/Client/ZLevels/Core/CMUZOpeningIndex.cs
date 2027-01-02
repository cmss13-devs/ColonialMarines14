using System.Numerics;
using Robust.Shared.Maths;

namespace Content.Client.CMU14.ZLevels.Core;

/// <summary>
/// Broad phase for fragmented openings. Each bit names an original rectangle.
/// Coarse bins can admit extra candidates, never exclude an exact intersection.
/// Callers still clip the real rectangles in their original order.
/// </summary>
internal sealed class CMUZOpeningIndex
{
    private const int Bins = 16;
    private struct Edges
    {
        public ulong Left, Right, Bottom, Top;
    }

    private Edges[] _bins = [];
    private Vector2 _origin;
    private Vector2 _scale;
    private int _count;
    private bool _indexed;

    public void Build(IReadOnlyList<Box2> rectangles, Box2 world, bool enabled = true)
    {
        _count = rectangles.Count;
        _indexed = false;
        if (!enabled || _count is < 32 or > 1024 || world.Width <= 0 || world.Height <= 0)
            return;
        _origin = world.BottomLeft;
        _scale = new Vector2(Bins / world.Width, Bins / world.Height);
        if (!float.IsFinite(_origin.X) || !float.IsFinite(_origin.Y) ||
            !float.IsFinite(_scale.X) || !float.IsFinite(_scale.Y) || _scale.X == 0 || _scale.Y == 0)
            return;

        var length = ((_count + 63) / 64) * Bins;
        if (_bins.Length < length)
            _bins = new Edges[length];
        else
            Array.Clear(_bins, 0, length);

        for (var i = 0; i < _count; i++)
        {
            var r = rectangles[i];
            if (!(r.Left <= r.Right && r.Bottom <= r.Top))
                return;
            var offset = (i / 64) * Bins;
            var bit = 1UL << (i % 64);
            _bins[offset + X(r.Left)].Left |= bit;
            _bins[offset + X(r.Right)].Right |= bit;
            _bins[offset + Y(r.Bottom)].Bottom |= bit;
            _bins[offset + Y(r.Top)].Top |= bit;
        }

        // At a query's right edge we want every rectangle starting at or
        // before that bin. At its left edge we want every one ending after it.
        for (var offset = 0; offset < length; offset += Bins)
        {
            for (var i = 1; i < Bins; i++)
            {
                var lo = offset + i;
                var hi = offset + Bins - 1 - i;
                _bins[lo].Left |= _bins[lo - 1].Left;
                _bins[lo].Bottom |= _bins[lo - 1].Bottom;
                _bins[hi].Right |= _bins[hi + 1].Right;
                _bins[hi].Top |= _bins[hi + 1].Top;
            }
        }
        _indexed = true;
    }

    private int X(float x) => (int)Math.Clamp((x - _origin.X) * _scale.X, 0f, Bins - 1f);
    private int Y(float y) => (int)Math.Clamp((y - _origin.Y) * _scale.Y, 0f, Bins - 1f);

    public Candidates Query(Box2 area) => new(this, area);

    public struct Candidates
    {
        private readonly Edges[]? _bins;
        private readonly int _count, _left, _right, _bottom, _top;
        private int _next;
        private ulong _remaining;

        internal Candidates(CMUZOpeningIndex index, Box2 area)
        {
            _count = index._count;
            if (!index._indexed || !(area.Left <= area.Right && area.Bottom <= area.Top))
                return;
            _bins = index._bins;
            _left = index.X(area.Left);
            _right = index.X(area.Right);
            _bottom = index.Y(area.Bottom);
            _top = index.Y(area.Top);
        }

        public bool MoveNext(out int index)
        {
            if (_bins == null)
            {
                index = _next++;
                return index < _count;
            }

            while (_remaining == 0)
            {
                if (_next >= _count)
                {
                    index = -1;
                    return false;
                }
                var offset = (_next / 64) * Bins;
                _remaining = _bins[offset + _right].Left & _bins[offset + _left].Right &
                             _bins[offset + _top].Bottom & _bins[offset + _bottom].Top;
                _next += 64;
            }

            index = _next - 64 + BitOperations.TrailingZeroCount(_remaining);
            _remaining &= _remaining - 1;
            return true;
        }
    }
}
