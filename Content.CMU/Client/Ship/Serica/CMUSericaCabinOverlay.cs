using System.Numerics;
using Content.Client.CMU14.Fighter;
using Content.Shared.CMU14.Ship.Serica;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Ship.Serica;

/// <summary>
/// Reflect the sky in exterior glass and project it onto the deck. Only the
/// reflection and fixture highlights draw above marines, still below FOV.
/// </summary>
internal sealed class CMUSericaCabinOverlay(
    IEntityManager entities, IPrototypeManager prototypes, IGameTiming time, ITileDefinitionManager tiles) : Overlay
{
    private static readonly Vector2i[] Normals = [new(0, 1), new(0, -1), new(1, 0), new(-1, 0)];
    private readonly SharedMapSystem _map = entities.System<SharedMapSystem>();
    private readonly SharedTransformSystem _transform = entities.System<SharedTransformSystem>();
    private readonly EntityQuery<OccluderComponent> _occluders = entities.GetEntityQuery<OccluderComponent>();
    private readonly DrawVertexUV2DColor[] _vertices = new DrawVertexUV2DColor[6 * 3 * 128];
    private ShaderInstance? _glass;
    private ShaderInstance? _pools;
    private FighterParticleBatch? _glow;
    private int _count;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities | OverlaySpace.WorldSpaceBelowFOV;

    protected override void Draw(in OverlayDrawArgs args)
    {
        var decks = entities.EntityQueryEnumerator<CMUSericaDeckComponent, TransformComponent, MapGridComponent>();
        while (decks.MoveNext(out var grid, out var deck, out var xform, out var mapGrid))
        {
            if (xform.MapID != args.MapId || deck.Phase != CMUSericaPhase.Descending)
                continue;

            var t = (float)(time.CurTime - deck.ApproachStarted).TotalSeconds;
            if (t <= 0 || t > CMUSericaState.ApproachSeconds + 1)
                continue;

            var foreground = args.Space == OverlaySpace.WorldSpaceBelowFOV;
            var view = args.WorldAABB.Enlarged(foreground ? 2 : 5);
            var world = _transform.GetWorldMatrix(grid);
            _count = 0;
            var windows = entities.EntityQueryEnumerator<CMUSericaViewportComponent, TransformComponent>();
            while (windows.MoveNext(out _, out var window))
            {
                if (window.GridUid != grid || !window.Anchored ||
                    !view.Contains(Vector2.Transform(window.LocalPosition, world)))
                    continue;

                var index = window.LocalPosition.Floored();
                var inward = Inward(_map, tiles, grid, mapGrid, index);
                if (inward == Vector2i.Zero)
                    continue;

                // Stop each shaft separately at closed doors, shutters and bulkheads.
                if (Blocked(grid, mapGrid, index))
                    continue;
                var distance = 0;
                if (!foreground)
                {
                    while (distance < 4 && !Blocked(grid, mapGrid, index + inward * (distance + 1)))
                        distance++;
                    if (distance == 0)
                        continue;
                }

                AddWindow(window.LocalPosition, inward, world, foreground ? -0.5f : 0.5f, distance + 0.5f);
            }

            if (_count > 0)
            {
                _glass ??= prototypes.Index(CMUSericaReentrySystem.Reentry).InstanceUnique();
                CMUSericaReentrySystem.SetSky(_glass, deck, t, true);
                args.WorldHandle.UseShader(_glass);
                args.WorldHandle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, Texture.White,
                    _vertices.AsSpan(0, _count));
                args.WorldHandle.UseShader(null);
            }

            if (foreground)
                DrawFixtures(args.WorldHandle, grid, deck, world, view, t);
            else
                DrawPools(args.WorldHandle, grid, mapGrid, world, view, t);
        }
    }

    // Some windows have a strip of armor outside rather than empty space.
    internal static Vector2i Inward(SharedMapSystem map, ITileDefinitionManager tiles,
        EntityUid grid, MapGridComponent mapGrid, Vector2i index)
    {
        foreach (var outward in Normals)
        {
            var tile = map.GetTileRef(grid, mapGrid, index + outward).Tile;
            if (tile.IsEmpty || tiles[tile.TypeId].ID.Contains("OuterHull", StringComparison.OrdinalIgnoreCase))
                return -outward;
        }
        return Vector2i.Zero;
    }

    private bool Blocked(EntityUid grid, MapGridComponent mapGrid, Vector2i index)
    {
        if (_map.GetTileRef(grid, mapGrid, index).Tile.IsEmpty)
            return true;
        var anchored = _map.GetAnchoredEntities(grid, mapGrid, index);
        while (anchored.MoveNext(out var uid))
        {
            if (_occluders.TryComp(uid, out var occluder) && occluder.Enabled)
                return true;
        }
        return false;
    }

    // UV is the position on the ship, UV2 is width and depth in a window's
    // local frame. Both passes use one batch even on the nine-pane bridge.
    private void AddWindow(Vector2 center, Vector2 inward, Matrix3x2 world, float start, float end)
    {
        if (_count + 6 > _vertices.Length)
            return;
        var across = new Vector2(inward.Y, -inward.X);
        Add(-0.5f, start);
        Add(0.5f, start);
        Add(-0.5f, end);
        Add(-0.5f, end);
        Add(0.5f, start);
        Add(0.5f, end);

        void Add(float x, float y)
        {
            var local = center + x * across + y * inward;
            _vertices[_count++] = new(Vector2.Transform(local, world), local, Color.White) { UV2 = new(x, y) };
        }
    }

    // Draw on the deck under the crew. Each tube illuminates up to three
    // strips, shortened independently at the first solid tile. The near
    // strip remains visible even when a lamp faces a narrow passage.
    private void DrawPools(DrawingHandleWorld handle, EntityUid grid, MapGridComponent mapGrid,
        Matrix3x2 world, Box2 view, float elapsed)
    {
        _count = 0;
        var lamps = entities.EntityQueryEnumerator<CMUSericaLightComponent, PointLightComponent, TransformComponent>();
        while (lamps.MoveNext(out var fixture, out var light, out var xform))
        {
            if (xform.GridUid != grid || !xform.Anchored || !light.Enabled || light.Energy <= 0 ||
                !view.Contains(Vector2.Transform(xform.LocalPosition, world)))
                continue;

            var anchor = xform.LocalPosition.Floored();
            var inward = new Vector2i(-Math.Sign(fixture.Lens.X), -Math.Sign(fixture.Lens.Y));
            var across = new Vector2i(inward.Y, -inward.X);
            var color = Color.FromSrgb(light.Color).WithAlpha(Math.Min(light.Energy, 1f));
            var amber = Math.Clamp((light.Color.G - 0.28f) * 2, 0, 1) * (1 - light.Color.B);
            var data = new Vector2(anchor.Y * 0.36f + anchor.X * 0.11f, amber);
            var offset = fixture.Lens.Length();
            var center = xform.LocalPosition + fixture.Lens;
            var length = 0;
            while (length < 4 && !Blocked(grid, mapGrid, anchor + inward * length))
                length++;
            if (length == 0)
                continue;
            for (var i = -1; i <= 1; i++)
            {
                var reach = length;
                if (i != 0)
                {
                    reach = 0;
                    while (reach < length && !Blocked(grid, mapGrid, anchor + across * i + inward * reach))
                        reach++;
                }
                if (reach == 0 || _count + 6 > _vertices.Length)
                    continue;

                var end = reach - 0.5f + offset;
                Add(i - 0.5f, 0);
                Add(i + 0.5f, 0);
                Add(i - 0.5f, end);
                Add(i - 0.5f, end);
                Add(i + 0.5f, 0);
                Add(i + 0.5f, end);
            }

            void Add(float x, float y)
            {
                var local = center + (Vector2) across * x + (Vector2) inward * y;
                _vertices[_count++] = new(Vector2.Transform(local, world), new Vector2(x, y), color) { UV2 = data };
            }
        }

        if (_count == 0)
            return;
        _pools ??= prototypes.Index(CMUSericaReentrySystem.Reentry).InstanceUnique();
        _pools.SetParameter("cabin", 2f);
        _pools.SetParameter("elapsed", elapsed);
        handle.UseShader(_pools);
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, Texture.White, _vertices.AsSpan(0, _count));
        handle.UseShader(null);
    }

    // Match the actual lamp bus, including power cuts, broken tubes and the
    // directional flash on a launch. Keep the glint close to the housing.
    private void DrawFixtures(DrawingHandleWorld handle, EntityUid grid, CMUSericaDeckComponent deck,
        Matrix3x2 world, Box2 view, float t)
    {
        _glow ??= new FighterParticleBatch();
        _glow.Clear();
        var lamps = entities.EntityQueryEnumerator<CMUSericaLightComponent, PointLightComponent, TransformComponent>();
        while (lamps.MoveNext(out var fixture, out var light, out var xform))
        {
            if (xform.GridUid != grid || !xform.Anchored || !light.Enabled)
                continue;

            var local = xform.LocalPosition + fixture.Lens;
            var pos = Vector2.Transform(local, world);
            if (!view.Contains(pos))
                continue;

            var normal = -Vector2.Normalize(Vector2.TransformNormal(fixture.Lens, world));
            var tangent = new Vector2(normal.Y, -normal.X);
            var power = Math.Clamp(light.Energy, 0, 1);
            var color = light.Color;
            if (power > 0)
            {
                var half = fixture.Lens.LengthSquared() > 0.15f ? 0.36f : 0.12f;
                _glow.Trail(pos - tangent * half, pos + tangent * half, 0.10f, color.WithAlpha(0.83f * power));
                _glow.Mote(pos, new Vector2(0.85f), color.WithAlpha(0.29f * power));
                if (color.R > 0.92f && color.G is > 0.68f and < 0.9f && color.B < 0.32f)
                {
                    var anchor = xform.LocalPosition.Floored();
                    var sweep = MathF.Sin(t * 4.1f + anchor.Y * 0.36f + anchor.X * 0.11f);
                    var glint = pos + tangent * (sweep * half);
                    _glow.Mote(glint, new Vector2(0.21f), new Color(1f, 0.92f, 0.58f, power * 0.76f));
                }
            }

            // Loose dust falls out of the overheads as the pressure wave passes.
            // A real launch rattles the firing side first, including on a late join.
            var age = RattleAge(t, local, deck.LastLaunch, deck.PortLaunch);
            if (age is < 0 or >= 1.65f)
                continue;
            for (var i = 0; i < 9; i++)
            {
                var seed = i * 2.4f + local.X * 3.1f + local.Y;
                var life = age - 0.06f * i;
                if (life is <= 0 or >= 1.15f)
                    continue;
                var drift = normal * (0.25f + 0.33f * life) + tangent * (MathF.Sin(seed) * (0.32f + life * 0.47f));
                var p = pos + drift - Vector2.UnitY * (life * life * 0.76f);
                var alpha = life * (1.15f - life);
                _glow.Trail(p, p + Vector2.UnitY * (0.04f + life * 0.12f), 0.038f,
                    new Color(1f, 0.87f, 0.64f, alpha * 1.8f));
                if (i % 4 == 0)
                    _glow.Mote(p, new Vector2(0.26f + life * 0.49f),
                        new Color(0.88f, 0.78f, 0.68f, alpha * 0.45f), seed, true, seed);
            }
        }
        _glow.Draw(handle, t);
    }

    internal static float RattleAge(float elapsed, Vector2 p, float? launch, bool port)
    {
        var age = PressureAge(elapsed, p);
        if (launch is { } shot && elapsed - shot is >= 0 and < 2.5f)
            age = elapsed - shot - MathF.Abs(p.X - (port ? -20.5f : 18.5f)) * 0.017f;
        return age;
    }

    internal static float PressureAge(float elapsed, Vector2 p)
    {
        var front = elapsed switch
        {
            < 90 => CMUSericaState.AtmosphericEntry,
            < 120 => 104,
            < 150 => 138,
            _ => 175,
        };
        return elapsed - front - (p.Y + 0.007f * p.X * p.X) / 19f;
    }

    protected override void DisposeBehavior()
    {
        _glow?.Dispose();
        _glass?.Dispose();
        _pools?.Dispose();
        base.DisposeBehavior();
    }
}
