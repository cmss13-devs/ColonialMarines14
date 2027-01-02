using Robust.Client.Graphics;
using Robust.Shared.Map;

namespace Content.Client.Light;

/// <summary>
/// A viewport may render two maps in succession. Each finished blur must stay
/// paired with the geometry that produced it. The blur scratch texture is shared.
/// </summary>
internal sealed class CMUOcclusionTargets : IDisposable
{
    internal sealed class Layer
    {
        public MapId Map;
        public readonly CMUOcclusionFrame Frame = new();
        public IRenderTexture? AOTarget;
    }

    private Layer? _last;
    private Layer? _previous;
    private Vector2i _size;
    public IRenderTexture? AOBlurBuffer;

    public Layer Select(MapId map, Vector2i size)
    {
        if (_size != size)
        {
            Dispose();
            _size = size;
        }

        if (_last != null && _last.Map == map)
            return _last;

        // Reassign the older target on a third map. No allocation on an
        // ordinary one-floor view beyond the first layer.
        var layer = _previous ?? new Layer();
        if (layer.Map != map)
        {
            layer.Map = map;
            layer.Frame.Invalidate();
        }
        _previous = _last;
        _last = layer;
        return layer;
    }

    public void Dispose()
    {
        _last?.AOTarget?.Dispose();
        _previous?.AOTarget?.Dispose();
        AOBlurBuffer?.Dispose();
        _last = null;
        _previous = null;
        AOBlurBuffer = null;
    }
}
