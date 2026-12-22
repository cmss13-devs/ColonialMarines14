using System.Numerics;
using Content.Shared.CMU14.Camera;
using Robust.Client.GameObjects;
using Robust.Shared.Map.Components;

namespace Content.Client.CMU14.Camera;

/// <summary>
///     Puts a wall camera's sprite on the face of the wall it hangs on. A camera faces away from its
///     wall (local south), so the wall is either the tile it stands on or the tile behind it (local
///     north). The sprite slides along that line to the wall's face; sideways it stays where it was
///     mapped. With no wall either way it's left where it is.
/// </summary>
public sealed class CMUWallMountedCameraSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(0.5);

    private EntityQuery<OccluderComponent> _occluderQuery;
    private TimeSpan _accumulated;

    public override void Initialize()
    {
        base.Initialize();
        _occluderQuery = GetEntityQuery<OccluderComponent>();
    }

    public override void FrameUpdate(float frameTime)
    {
        // Walls stream in after cameras do and rarely change, so a few checks a second is plenty.
        _accumulated += TimeSpan.FromSeconds(frameTime);
        if (_accumulated < Interval)
            return;

        _accumulated = TimeSpan.Zero;
        var query = EntityQueryEnumerator<CMUWallMountedCameraComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var camera, out var sprite, out var xform))
        {
            var offset = camera.Enabled ? GetMountOffset(xform) : Vector2.Zero;
            if (sprite.Offset != offset)
                _sprite.SetOffset((uid, sprite), offset);
        }
    }

    /// <summary>
    ///     The sprite offset, in the camera's own frame, that puts it on its wall's face.
    /// </summary>
    public Vector2 GetMountOffset(TransformComponent xform)
    {
        if (xform.GridUid is not { } gridUid ||
            xform.ParentUid != gridUid ||
            !TryComp(gridUid, out MapGridComponent? grid))
        {
            return Vector2.Zero;
        }

        // The way back to the wall, snapped to the grid.
        var back = xform.LocalRotation.RotateVec(new Vector2(0, 1));
        back = MathF.Abs(back.X) > MathF.Abs(back.Y)
            ? new Vector2(MathF.Sign(back.X), 0)
            : new Vector2(0, MathF.Sign(back.Y));

        var size = grid.TileSize;
        var pos = xform.LocalPosition;
        var tile = new Vector2i((int) MathF.Floor(pos.X / size), (int) MathF.Floor(pos.Y / size));
        var centre = (new Vector2(tile.X, tile.Y) + new Vector2(0.5f)) * size;

        Vector2 face;
        if (TileOccluded(gridUid, grid, tile))
            face = centre - back * (size / 2f); // on the wall: its front face
        else if (TileOccluded(gridUid, grid, tile + new Vector2i((int) back.X, (int) back.Y)))
            face = centre + back * (size / 2f); // in front of the wall: the face behind it
        else
            return Vector2.Zero;

        return new Vector2(0, Vector2.Dot(face - pos, back));
    }

    private bool TileOccluded(EntityUid gridUid, MapGridComponent grid, Vector2i tile)
    {
        var anchored = _map.GetAnchoredEntitiesEnumerator(gridUid, grid, tile);
        while (anchored.MoveNext(out var ent))
        {
            if (_occluderQuery.TryComp(ent, out var occluder) && occluder.Enabled)
                return true;
        }

        return false;
    }
}
