using System.Numerics;
using System.Runtime.InteropServices;
using Robust.Shared.Map;

namespace Content.Client.Light;

/// <summary>
/// Exact inputs to one viewport's blurred occlusion texture. Keep the polygons themselves
/// because an occluder can move or be edited without a change to the tiles under it.
/// </summary>
internal sealed class CMUOcclusionFrame
{
    internal readonly record struct Input(MapId Map, Vector2i ViewSize, Vector2 RenderScale,
        Vector2 Zoom, float BlurFactor, float Expansion, Matrix3x2 WorldToTarget);
    internal readonly record struct Polygon(Matrix3x2 Matrix, int Start, int Length);

    private List<Polygon> _polygons = new();
    private List<Polygon> _lastPolygons = new();
    private List<Vector2> _vertices = new();
    private List<Vector2> _lastVertices = new();
    private Input _input;
    private Input _last;
    private bool _valid;

    // The launcher verifier requires spans to stay local to their consuming methods.
    internal List<Polygon> Polygons => _polygons;
    internal List<Vector2> Vertices => _vertices;

    internal void Begin(Input input, bool newTarget)
    {
        _input = input;
        _polygons.Clear();
        _vertices.Clear();
        if (newTarget)
            _valid = false;
    }

    internal void Add(ReadOnlySpan<Vector2> polygon, Matrix3x2 transform)
    {
        if (polygon.Length < 3)
            return;
        _polygons.Add(new Polygon(transform, _vertices.Count, polygon.Length));
        _vertices.AddRange(polygon);
    }

    internal bool CanReuse()
    {
        return _valid && _input == _last &&
               CollectionsMarshal.AsSpan(_polygons).SequenceEqual(CollectionsMarshal.AsSpan(_lastPolygons)) &&
               CollectionsMarshal.AsSpan(_vertices).SequenceEqual(CollectionsMarshal.AsSpan(_lastVertices));
    }

    internal void Invalidate() => _valid = false;

    internal void Commit()
    {
        (_lastPolygons, _polygons) = (_polygons, _lastPolygons);
        (_lastVertices, _vertices) = (_vertices, _lastVertices);
        _last = _input;
        _valid = true;
    }
}
