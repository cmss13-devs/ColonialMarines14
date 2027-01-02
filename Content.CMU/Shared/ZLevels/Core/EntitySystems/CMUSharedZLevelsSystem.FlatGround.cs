using System.Numerics;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Robust.Shared.Map.Components;

namespace Content.Shared.CMU14.ZLevels.Core.EntitySystems;

public abstract partial class CMUSharedZLevelsSystem
{
    // Client interpolation can combine a step and a turn only if neither can change the
    // actor's support. Check the current tiles and anchors, even on a second move this tick.
    // Nothing survives a tile edit, ramp deployment or change of parent.
    protected bool IsFlatClientStep(EntityUid uid, CMUZPhysicsComponent physics, EntityUid map,
        Vector2 from, Vector2 to)
    {
        if (_debugFalling || _vehicleTraversalQuery.HasComp(uid))
            return false;

        // On a map grid a nearby child grid may take over both support and traversal.
        // Cover the full search of TryFindGridAt, including the smaller deck probe.
        if (_movementGridTreeQuery.TryComp(map, out var tree) && tree.Tree.ProxyCount != 0)
        {
            var nearby = false;
            var margin = new Vector2(0.2f);
            _map.FindGridsIntersecting(map, new Box2(to - margin, to + margin), ref nearby,
                static (EntityUid _, MapGridComponent _, ref bool hit) =>
                {
                    hit = true;
                    return false;
                },
                approx: true, includeMap: false);
            if (nearby)
                return false;
        }

        if (!_gridQuery.TryComp(map, out var grid))
            return false;
        if (!_zMapQuery.HasComp(map))
            return true;

        if (physics.LocalPosition != 0f || physics.Velocity != 0f)
            return false;

        var local = _map.WorldToLocal(map, grid, to) / grid.TileSize;
        var tile = new Vector2i((int)MathF.Floor(local.X), (int)MathF.Floor(local.Y));
        if (!_map.TryGetTileRef(map, grid, tile, out var current) ||
            CMUZLevelOpeningCache.IsFallThroughTile(current.Tile, TilDefMan))
            return false;

        // Longer steps can sample intermediate ramps. Only accept those if the entire
        // segment stays in this tile and all nine potential support tiles are clear.
        var sweep = Vector2.Distance(from, to) > MoveGroundSnapSweepStep;
        if (sweep && _map.WorldToTile(map, grid, from) != tile)
            return false;
        for (var x = -1; x <= 1; x++)
        for (var y = -1; y <= 1; y++)
        {
            var adjacent = tile + new Vector2i(x, y);
            if (!sweep && !CanReachHighGroundSupport(local - new Vector2(adjacent.X, adjacent.Y)))
                continue;

            var anchors = _map.GetAnchoredEntities(map, grid, adjacent);
            while (anchors.MoveNext(out var anchor))
            {
                if (_highgroundQuery.HasComp(anchor.Value) ||
                    x == 0 && y == 0 && _fallThroughQuery.HasComp(anchor.Value))
                    return false;
            }
        }
        return true;
    }
}
