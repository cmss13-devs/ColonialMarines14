using System.Numerics;
using Content.Shared._RMC14.Mobs;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared.CMU14.Xenonids.Queen;
using Content.Shared.Movement.Pulling.Components;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Enums;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Client.CMU14.Xenonids.Queen;

/// <summary>
/// Renders CMSS13-style glowing pale-green dotted perimeter borders around Reclamation Pulse zones for xenonids,
/// and a xeno-only directional beacon toward the nearest friendly Brood Aegis while rescuing an ally.
/// </summary>
public sealed partial class CMUQueenReclamationPulseOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> UnshadedShader = "unshaded";
    private static readonly Color OuterColor = Color.FromHex("#266D26").WithAlpha(0.95f);
    private static readonly Color MidColor = Color.FromHex("#51AC51");
    private static readonly Color CoreColor = Color.FromHex("#76FF76");

    private const float Pixel = 1f / 32f;
    private const float EdgeInset = 2f * Pixel;
    private static readonly float[] DotOffsets = [0.125f, 0.375f, 0.625f, 0.875f];

    [Dependency] private IEntityManager _entity = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    private readonly SharedXenoHiveSystem _hive;
    private readonly SharedMapSystem _map;
    private readonly SharedTransformSystem _transform;
    private readonly ShaderInstance _shader;

    private readonly Dictionary<EntityUid, HashSet<Vector2i>> _gridTiles = new();
    private readonly Stack<HashSet<Vector2i>> _setPool = new();

    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    public CMUQueenReclamationPulseOverlay()
    {
        IoCManager.InjectDependencies(this);

        _hive = _entity.System<SharedXenoHiveSystem>();
        _map = _entity.System<SharedMapSystem>();
        _transform = _entity.System<SharedTransformSystem>();
        _shader = _prototypes.Index(UnshadedShader).Instance();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var local = _players.LocalEntity;
        if (!_entity.HasComponent<XenoComponent>(local) && !_entity.HasComponent<CMGhostXenoHudComponent>(local))
            return;

        foreach (var set in _gridTiles.Values)
        {
            set.Clear();
            _setPool.Push(set);
        }
        _gridTiles.Clear();

        var tiles = _entity.AllEntityQueryEnumerator<CMUQueenReclamationPulseTileComponent, TransformComponent>();
        while (tiles.MoveNext(out _, out _, out var xform))
        {
            if (xform.MapID != args.MapId || xform.GridUid is not { } gridUid)
                continue;

            if (!_entity.TryGetComponent(gridUid, out MapGridComponent? grid))
                continue;

            var tilePos = _map.CoordinatesToTile(gridUid, grid, xform.Coordinates);
            if (!_gridTiles.TryGetValue(gridUid, out var gridSet))
            {
                gridSet = _setPool.Count > 0 ? _setPool.Pop() : new HashSet<Vector2i>();
                _gridTiles.Add(gridUid, gridSet);
            }

            gridSet.Add(tilePos);
        }

        var hasBeaconTarget = TryGetNearestBroodAegisBeacon(local, args.MapId, out var playerWorldPos, out var aegisWorldPos);
        if (_gridTiles.Count == 0 && !hasBeaconTarget)
            return;

        var handle = args.WorldHandle;
        handle.UseShader(_shader);

        foreach (var (gridUid, gridSet) in _gridTiles)
        {
            if (gridSet.Count == 0)
                continue;

            handle.SetTransform(_transform.GetWorldMatrix(gridUid));

            foreach (var tile in gridSet)
            {
                var topExposed = !gridSet.Contains(tile + new Vector2i(0, 1));
                var bottomExposed = !gridSet.Contains(tile + new Vector2i(0, -1));
                var rightExposed = !gridSet.Contains(tile + new Vector2i(1, 0));
                var leftExposed = !gridSet.Contains(tile + new Vector2i(-1, 0));

                if (topExposed)
                    DrawHorizontalEdge(handle, tile.X, tile.Y + 1f - EdgeInset);

                if (bottomExposed)
                    DrawHorizontalEdge(handle, tile.X, tile.Y + EdgeInset);

                if (rightExposed)
                    DrawVerticalEdge(handle, tile.X + 1f - EdgeInset, tile.Y);

                if (leftExposed)
                    DrawVerticalEdge(handle, tile.X + EdgeInset, tile.Y);

                // Outer corners where two exposed edges meet.
                if (topExposed && rightExposed)
                    DrawCornerDot(handle, tile.X + 1f - EdgeInset, tile.Y + 1f - EdgeInset);
                if (topExposed && leftExposed)
                    DrawCornerDot(handle, tile.X + EdgeInset, tile.Y + 1f - EdgeInset);
                if (bottomExposed && rightExposed)
                    DrawCornerDot(handle, tile.X + 1f - EdgeInset, tile.Y + EdgeInset);
                if (bottomExposed && leftExposed)
                    DrawCornerDot(handle, tile.X + EdgeInset, tile.Y + EdgeInset);

                // Inner (concave) corners around walls/obstacles.
                if (!topExposed && !rightExposed && !gridSet.Contains(tile + new Vector2i(1, 1)))
                    DrawCornerDot(handle, tile.X + 1f - EdgeInset, tile.Y + 1f - EdgeInset);
                if (!topExposed && !leftExposed && !gridSet.Contains(tile + new Vector2i(-1, 1)))
                    DrawCornerDot(handle, tile.X + EdgeInset, tile.Y + 1f - EdgeInset);
                if (!bottomExposed && !rightExposed && !gridSet.Contains(tile + new Vector2i(1, -1)))
                    DrawCornerDot(handle, tile.X + 1f - EdgeInset, tile.Y + EdgeInset);
                if (!bottomExposed && !leftExposed && !gridSet.Contains(tile + new Vector2i(-1, -1)))
                    DrawCornerDot(handle, tile.X + EdgeInset, tile.Y + EdgeInset);
            }
        }

        handle.SetTransform(Matrix3x2.Identity);

        if (hasBeaconTarget)
            DrawAegisBeacon(handle, playerWorldPos, aegisWorldPos);

        handle.UseShader(null);
    }

    private bool TryGetNearestBroodAegisBeacon(
        EntityUid? local,
        Robust.Shared.Map.MapId mapId,
        out Vector2 playerWorldPos,
        out Vector2 aegisWorldPos)
    {
        playerWorldPos = Vector2.Zero;
        aegisWorldPos = Vector2.Zero;

        if (local is not { } player ||
            !_entity.HasComponent<CMUQueenReclamationPulseComponent>(player) ||
            !_entity.TryGetComponent<PullerComponent>(player, out var puller) ||
            puller.Pulling is not { } pulled ||
            !_entity.HasComponent<XenoComponent>(pulled) ||
            !_hive.FromSameHive(player, pulled) ||
            !_entity.TryGetComponent<TransformComponent>(player, out var playerXform) ||
            playerXform.MapID != mapId)
        {
            return false;
        }

        playerWorldPos = _transform.GetWorldPosition(playerXform);
        var bestDistSq = float.MaxValue;
        var found = false;

        var nodes = _entity.AllEntityQueryEnumerator<CMUQueenBroodAegisComponent, TransformComponent>();
        while (nodes.MoveNext(out var nodeUid, out _, out var nodeXform))
        {
            if (nodeXform.MapID != mapId || !_hive.FromSameHive(player, nodeUid))
                continue;

            var nodePos = _transform.GetWorldPosition(nodeXform);
            var distSq = Vector2.DistanceSquared(playerWorldPos, nodePos);
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                aegisWorldPos = nodePos;
                found = true;
            }
        }

        return found;
    }

    private static void DrawAegisBeacon(DrawingHandleWorld handle, Vector2 playerPos, Vector2 aegisPos)
    {
        var delta = aegisPos - playerPos;
        var dist = delta.Length();
        if (dist > 1.25f)
        {
            var dir = delta / dist;
            var perp = new Vector2(-dir.Y, dir.X);
            var tip = playerPos + dir * 1.05f;
            var left = tip - dir * 0.28f + perp * 0.22f;
            var right = tip - dir * 0.28f - perp * 0.22f;

            handle.DrawLine(left, tip, OuterColor);
            handle.DrawLine(right, tip, OuterColor);
            handle.DrawLine(left + dir * (0.5f * Pixel), tip - dir * (0.5f * Pixel), CoreColor);
            handle.DrawLine(right + dir * (0.5f * Pixel), tip - dir * (0.5f * Pixel), CoreColor);
            DrawCornerDot(handle, tip.X, tip.Y);
        }

        handle.DrawCircle(aegisPos, 0.72f, OuterColor.WithAlpha(0.55f), filled: false);
        handle.DrawCircle(aegisPos, 0.68f, CoreColor.WithAlpha(0.85f), filled: false);
    }

    private static void DrawHorizontalEdge(DrawingHandleWorld handle, float tileX, float edgeY)
    {
        foreach (var offset in DotOffsets)
        {
            var cx = tileX + offset;
            DrawDot(handle, cx, edgeY, 2f * Pixel, 1.5f * Pixel, 1f * Pixel, 1f * Pixel);
        }
    }

    private static void DrawVerticalEdge(DrawingHandleWorld handle, float edgeX, float tileY)
    {
        foreach (var offset in DotOffsets)
        {
            var cy = tileY + offset;
            DrawDot(handle, edgeX, cy, 1.5f * Pixel, 2f * Pixel, 1f * Pixel, 1f * Pixel);
        }
    }

    private static void DrawCornerDot(DrawingHandleWorld handle, float cx, float cy)
    {
        DrawDot(handle, cx, cy, 2f * Pixel, 2f * Pixel, 1f * Pixel, 1f * Pixel);
    }

    private static void DrawDot(
        DrawingHandleWorld handle,
        float cx,
        float cy,
        float outerHalfW,
        float outerHalfH,
        float coreHalfW,
        float coreHalfH)
    {
        handle.DrawRect(new Box2(cx - outerHalfW, cy - outerHalfH, cx + outerHalfW, cy + outerHalfH), OuterColor);
        handle.DrawRect(new Box2(cx - coreHalfW - 0.5f * Pixel, cy - coreHalfH - 0.5f * Pixel, cx + coreHalfW + 0.5f * Pixel, cy + coreHalfH + 0.5f * Pixel), MidColor);
        handle.DrawRect(new Box2(cx - coreHalfW, cy - coreHalfH, cx + coreHalfW, cy + coreHalfH), CoreColor);
    }
}
