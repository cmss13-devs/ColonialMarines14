using System.Numerics;
using System.Runtime.InteropServices;
using Robust.Client.Graphics;

namespace Content.Client.Light.EntitySystems;

/// <summary>One viewport's opaque floor stencil. No tile or camera motion is assumed between frames.</summary>
internal sealed class CMUGridMask
{
    private readonly record struct Batch(Matrix3x2 Matrix, int Start);
    private List<Batch> _batches = new();
    private List<Batch> _lastBatches = new();
    private List<WorldRect> _rectangles = new();
    private List<WorldRect> _lastRectangles = new();
    private bool _valid;
    internal IReadOnlyList<WorldRect> Rectangles => _rectangles;

    internal void Begin()
    {
        _rectangles.Clear();
        _batches.Clear();
    }

    internal void BeginGrid(Matrix3x2 matrix) => _batches.Add(new Batch(matrix, _rectangles.Count));

    internal void Add(Box2 tile)
    {
        // Join only directly touching strips on the same grid. Leave gaps and cutouts untouched.
        if (_rectangles.Count > _batches[^1].Start)
        {
            var last = _rectangles[^1].Rect;
            if (last.Left == tile.Left && last.Right == tile.Right && last.Top == tile.Bottom ||
                last.Bottom == tile.Bottom && last.Top == tile.Top && last.Right == tile.Left)
            {
                _rectangles[^1] = new WorldRect(last.Union(tile), Color.White);
                return;
            }
        }
        _rectangles.Add(new WorldRect(tile, Color.White));
    }

    internal bool CanReuse() => _valid &&
        CollectionsMarshal.AsSpan(_batches).SequenceEqual(CollectionsMarshal.AsSpan(_lastBatches)) &&
        CollectionsMarshal.AsSpan(_rectangles).SequenceEqual(CollectionsMarshal.AsSpan(_lastRectangles));

    internal void Render(DrawingHandleWorld handle, IRenderTexture target)
    {
        _valid = false;
        handle.RenderInRenderTarget(target, () =>
        {
            for (var i = 0; i < _batches.Count; i++)
            {
                var (matrix, start) = _batches[i];
                var end = i + 1 < _batches.Count ? _batches[i + 1].Start : _rectangles.Count;
                handle.SetTransform(matrix);
                handle.DrawRectsUnmodulated(CollectionsMarshal.AsSpan(_rectangles)[start..end]);
            }
        }, Color.Transparent);
        Commit();
    }

    internal void Commit()
    {
        (_lastBatches, _batches) = (_batches, _lastBatches);
        (_lastRectangles, _rectangles) = (_rectangles, _lastRectangles);
        _valid = true;
    }
}
