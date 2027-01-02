using System.Numerics;
using Robust.Client.Graphics;
using Robust.Shared.Map;

namespace Content.Client.Light;

/// <summary>
/// One viewport's inputs to the enlarged sky/roof texture. Collect them again every
/// frame so moving fixtures, weather, area changes and light colors remain live.
/// The viewport's actual lighting buffer, shadows and FOV are never cached here.
/// </summary>
internal sealed class CMUAmbientLightFrame
{
    internal readonly record struct Input(MapId Map, Vector2i Size, Vector2 Scale, Vector2 Zoom,
        float BlurFactor, Color Clear);
    internal readonly record struct Rect(Matrix3x2 Matrix, Box2 Bounds, Color Color);

    private List<Rect> _current = new();
    private List<Rect> _previous = new();
    private Input _input;
    private Input _last;
    private bool _valid;
    internal IReadOnlyList<Rect> Rectangles => _current;
    internal int RoofTiles { get; private set; }

    internal void Begin(Input input, bool newTarget)
    {
        _input = input;
        RoofTiles = 0;
        _current.Clear();
        if (newTarget)
            _valid = false;
    }

    // Only coalesce rectangular runs of touching, non-overlapping roof cells.
    // Never combine overlapping translucent glow rectangles.
    internal void Roof(in Matrix3x2 matrix, Box2 bounds, Color color)
    {
        RoofTiles++;
        if (_current.Count > 0)
        {
            var last = _current[^1];
            var b = last.Bounds;
            if (last.Color == color && last.Matrix == matrix &&
                (b.Bottom == bounds.Bottom && b.Top == bounds.Top && b.Right == bounds.Left ||
                 b.Left == bounds.Left && b.Right == bounds.Right && b.Top == bounds.Bottom))
            {
                _current[^1] = last with { Bounds = b.Union(bounds) };
                return;
            }
        }

        _current.Add(new Rect(matrix, bounds, color));
    }

    internal void Emission(in Matrix3x2 matrix, Box2 bounds, Color color)
        => _current.Add(new Rect(matrix, bounds, color));

    internal bool CanReuse()
    {
        if (!_valid || _input != _last || _current.Count != _previous.Count)
            return false;

        // Exact ordered comparison. Even a subpixel camera translation changes
        // the matrices. A hash alone cannot guarantee correct lighting.
        for (var i = 0; i < _current.Count; i++)
        {
            if (_current[i] != _previous[i])
                return false;
        }
        return true;
    }

    internal void Render(DrawingHandleWorld handle, IRenderTexture target)
    {
        _valid = false;
        handle.RenderInRenderTarget(target, () =>
        {
            Matrix3x2? active = null;
            foreach (var rect in _current)
            {
                if (active != rect.Matrix)
                {
                    handle.SetTransform(rect.Matrix);
                    active = rect.Matrix;
                }
                handle.DrawRect(rect.Bounds, rect.Color);
            }
        }, _input.Clear);
    }

    internal void Commit()
    {
        // Only called once the complete blur has succeeded.
        _last = _input;
        (_previous, _current) = (_current, _previous);
        _valid = true;
    }
}
