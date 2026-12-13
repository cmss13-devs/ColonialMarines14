using System.Numerics;
using Content.Shared.CMU14.Vehicle.Aev;
using Robust.Client.Graphics;
using Robust.Shared.Enums;

namespace Content.Client.CMU14.Vehicle.Aev;

/// <summary>
/// Draws the AEV's cables the way telephone cords are drawn, a little heavier: from the back of the hull, along the
/// slack lying on the ground, to whatever is on the end.
/// </summary>
public sealed class CMUAevCableOverlay : Overlay
{
    private readonly IEntityManager _entities;
    private readonly SharedTransformSystem _transform;
    private readonly CMUAevSystem _aev;
    private readonly List<Vector2> _points = new();

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities;

    public CMUAevCableOverlay(IEntityManager entities)
    {
        _entities = entities;
        _transform = entities.System<SharedTransformSystem>();
        _aev = entities.System<CMUAevSystem>();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.WorldHandle;
        var query = _entities.EntityQueryEnumerator<CMUAevCableComponent>();
        while (query.MoveNext(out _, out var cable))
        {
            if (cable.End is not { } end ||
                !_entities.TryGetComponent(cable.Vehicle, out TransformComponent? vehicleXform) ||
                !_entities.TryGetComponent(end, out TransformComponent? endXform) ||
                vehicleXform.MapID != args.MapId ||
                endXform.MapID != args.MapId)
            {
                continue;
            }

            _points.Clear();
            _points.Add(_aev.GetRearAnchor(cable.Vehicle));
            if (cable.PathMap == args.MapId)
                _points.AddRange(cable.Path);

            _points.Add(_transform.GetWorldPosition(endXform));

            var half = cable.Width / 2f;
            for (var i = 1; i < _points.Count; i++)
            {
                DrawSegment(handle, _points[i - 1], _points[i], half, cable.Color);
            }

            // Round the bends so the line lies like a cable rather than a chain of sticks.
            for (var i = 1; i < _points.Count - 1; i++)
            {
                handle.DrawCircle(_points[i], half, cable.Color);
            }
        }
    }

    private static void DrawSegment(DrawingHandleWorld handle, Vector2 from, Vector2 to, float half, Color color)
    {
        var delta = to - from;
        var length = delta.Length();
        if (length < 0.001f)
            return;

        var center = (from + to) / 2f;
        var box = new Box2(center.X - length / 2f, center.Y - half, center.X + length / 2f, center.Y + half);
        handle.DrawRect(new Box2Rotated(box, delta.ToAngle(), center), color);
    }
}

public sealed partial class CMUAevCableOverlaySystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;

    public override void Initialize()
    {
        _overlays.AddOverlay(new CMUAevCableOverlay(EntityManager));
    }

    public override void Shutdown()
    {
        _overlays.RemoveOverlay<CMUAevCableOverlay>();
    }
}
