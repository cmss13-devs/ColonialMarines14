using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._RMC14.Atmos;
using Content.Shared._RMC14.BlurredVision;
using Content.Shared._RMC14.Synth;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.Parasite;
using Content.Shared.Atmos.Components;
using Content.Shared.CMU14.Xenomorphs.Pathogen.FogPillar;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Walker;
using Content.Shared.Examine;
using Content.Shared.Maps;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.StatusEffect;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Xenomorphs.Pathogen.FogPillar;

/// <summary>
/// Handles Mycelial Fog Pillar cloud spawning, cleanup on destruction,
/// harmless vision obscuration for non-Pathogen mobs, and flame suppression.
/// </summary>
public sealed class CMUPathogenFogPillarSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly TurfSystem _turf = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedXenoHiveSystem _hive = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly StatusEffectQuerySystem _status = default!;
    [Dependency] private readonly FlammableSystem _flammable = default!;
    [Dependency] private readonly SharedRMCFlammableSystem _rmcFlammable = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    private readonly HashSet<EntityUid> _nearby = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CMUPathogenFogPillarComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<CMUPathogenFogPillarComponent, EntityTerminatingEvent>(OnTerminating);
    }

    private void OnStartup(Entity<CMUPathogenFogPillarComponent> ent, ref ComponentStartup args)
    {
        SpawnFogClouds(ent);
    }

    private void OnTerminating(Entity<CMUPathogenFogPillarComponent> ent, ref EntityTerminatingEvent args)
    {
        ClearFogClouds(ent);
    }

    public void SpawnFogClouds(Entity<CMUPathogenFogPillarComponent> ent)
    {
        ClearFogClouds(ent);

        var coords = Transform(ent.Owner).Coordinates;
        var originMap = _transform.ToMapCoordinates(coords);
        var gridUid = _transform.GetGrid(coords);
        if (gridUid == null || !TryComp(gridUid.Value, out MapGridComponent? grid))
            return;

        ent.Comp.GridUid = gridUid.Value;
        var centerTile = _map.LocalToTile(gridUid.Value, grid, coords);
        var radius = Math.Max(0, ent.Comp.CloudRadius);
        var radiusSq = radius * radius;
        var losRange = radius + 1.5f;

        for (var dx = -radius; dx <= radius; dx++)
        {
            for (var dy = -radius; dy <= radius; dy++)
            {
                if (dx * dx + dy * dy > radiusSq)
                    continue;

                var tileIdx = new Vector2i(centerTile.X + dx, centerTile.Y + dy);
                if (!_map.TryGetTileRef(gridUid.Value, grid, tileIdx, out var tileRef) || tileRef.Tile.IsEmpty)
                    continue;

                if (_turf.IsTileBlocked(tileRef, CollisionGroup.Impassable))
                    continue;

                var tileCoords = _map.GridTileToLocal(gridUid.Value, grid, tileIdx);
                var tileMap = _transform.ToMapCoordinates(tileCoords);

                if (dx != 0 || dy != 0)
                {
                    if (!_examine.InRangeUnOccluded(originMap, tileMap, losRange, e => e == ent.Owner))
                        continue;
                }

                ent.Comp.CoveredTiles.Add(tileIdx);

                // Avoid stacking duplicate fog clouds on the same tile across overlapping pillars.
                if (HasFogCloudOnTile(gridUid.Value, grid, tileIdx))
                    continue;

                var cloud = Spawn(ent.Comp.CloudPrototype, tileCoords);
                var cloudComp = EnsureComp<CMUPathogenFogPillarCloudComponent>(cloud);
                cloudComp.SourcePillar = ent.Owner;
                Dirty(cloud, cloudComp);
                _hive.SetSameHive(ent.Owner, cloud);
                ent.Comp.SpawnedClouds.Add(cloud);
            }
        }
    }

    private bool HasFogCloudOnTile(EntityUid gridUid, MapGridComponent grid, Vector2i tileIdx)
    {
        var anchored = _map.GetAnchoredEntitiesEnumerator(gridUid, grid, tileIdx);
        while (anchored.MoveNext(out var uid))
        {
            if (uid != null && HasComp<CMUPathogenFogPillarCloudComponent>(uid.Value))
                return true;
        }

        return false;
    }

    private void ClearFogClouds(Entity<CMUPathogenFogPillarComponent> ent)
    {
        foreach (var cloud in ent.Comp.SpawnedClouds)
        {
            if (!TerminatingOrDeleted(cloud))
                QueueDel(cloud);
        }

        ent.Comp.SpawnedClouds.Clear();
        ent.Comp.CoveredTiles.Clear();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<CMUPathogenFogPillarComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (now < comp.NextTickAt)
                continue;

            comp.NextTickAt = now + comp.TickInterval;

            if (comp.CoveredTiles.Count == 0 || comp.GridUid is not { } gridUid ||
                !TryComp(gridUid, out MapGridComponent? grid))
            {
                continue;
            }

            var originCoords = Transform(uid).Coordinates;
            _nearby.Clear();
            _lookup.GetEntitiesInRange(originCoords, comp.CloudRadius + 0.75f, _nearby, LookupFlags.All);

            foreach (var target in _nearby)
            {
                if (target == uid || TerminatingOrDeleted(target))
                    continue;

                var targetCoords = Transform(target).Coordinates;
                if (_transform.GetGrid(targetCoords) != gridUid)
                    continue;

                var tileIdx = _map.LocalToTile(gridUid, grid, targetCoords);
                if (!comp.CoveredTiles.Contains(tileIdx))
                    continue;

                // Smother ground tile fires (CMSS13 fogpillar.dm fire suppression parity)
                if (TryComp<TileFireComponent>(target, out var tileFire))
                {
                    _rmcFlammable.ReduceTileFireDuration((target, tileFire), comp.TileFireSuppression);
                    continue;
                }

                // Smother flames on burning mobs
                if (TryComp<FlammableComponent>(target, out var flammable) && flammable.OnFire)
                {
                    _flammable.AdjustFireStacks(target, -comp.FireSuppressionLevel, flammable);
                    if (flammable.FireStacks <= 0f)
                        _flammable.TryExtinguish((target, flammable));

                    _popup.PopupEntity(
                        Loc.GetString("cmu-pathogen-fog-pillar-smother"),
                        target,
                        target,
                        PopupType.Small);
                }

                // Harmless vision obscuration for non-Pathogen living mobs inside the fog
                if (ShouldObscureVision(uid, target) && comp.BlurDuration > TimeSpan.Zero)
                    _status.TryAddStatusEffect<RMCBlindedComponent>(target, "Blinded", comp.BlurDuration, true);
            }
        }
    }

    private bool ShouldObscureVision(EntityUid pillar, EntityUid target)
    {
        if (!HasComp<InfectableComponent>(target))
            return false;

        if (HasComp<XenoComponent>(target) ||
            HasComp<CMUPathogenWalkerComponent>(target) ||
            HasComp<SynthComponent>(target))
        {
            return false;
        }

        if (_mobState.IsDead(target) || _hive.FromSameHiveOrAlly(pillar, target))
            return false;

        return true;
    }
}
