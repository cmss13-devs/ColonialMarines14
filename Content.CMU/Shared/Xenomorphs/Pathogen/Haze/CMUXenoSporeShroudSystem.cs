using System.Numerics;
using Content.Shared._RMC14.BlurredVision;
using Content.Shared._RMC14.Slow;
using Content.Shared._RMC14.Synth;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.Parasite;
using Content.Shared._RMC14.Xenonids.Plasma;
using Content.Shared.CMU14.GasMask;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Walker;
using Content.Shared.Maps;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.StatusEffect;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Physics.Events;
using Robust.Shared.Timing;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Haze;

public sealed partial class CMUXenoSporeShroudSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly TurfSystem _turf = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly XenoPlasmaSystem _xenoPlasma = default!;
    [Dependency] private readonly SharedXenoHiveSystem _hive = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly RMCSlowSystem _slow = default!;
    [Dependency] private readonly StatusEffectQuerySystem _status = default!;
    [Dependency] private readonly SharedGasMaskSystem _gasMask = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CMUXenoSporeShroudComponent, CMUXenoSporeShroudActionEvent>(OnSporeShroudAction);
        SubscribeLocalEvent<CMUPathogenHazeCloudComponent, StartCollideEvent>(OnCloudStartCollide);
        SubscribeLocalEvent<CMUPathogenHazeCloudComponent, EndCollideEvent>(OnCloudEndCollide);
    }

    private void OnSporeShroudAction(Entity<CMUXenoSporeShroudComponent> ent, ref CMUXenoSporeShroudActionEvent args)
    {
        if (args.Handled || _mobState.IsDead(ent))
            return;

        if (!_transform.InRange(Transform(ent.Owner).Coordinates, args.Target, ent.Comp.Range))
        {
            _popup.PopupClient(Loc.GetString("cmu-xeno-haze-shroud-too-far"), ent.Owner, ent.Owner, PopupType.SmallCaution);
            return;
        }

        if (!_xenoPlasma.TryRemovePlasmaPopup((ent.Owner, null), ent.Comp.PlasmaCost))
            return;

        args.Handled = true;

        if (ent.Comp.Sound != null)
            _audio.PlayPredicted(ent.Comp.Sound, args.Target, ent.Owner);

        _popup.PopupPredicted(
            Loc.GetString("cmu-xeno-haze-shroud-self"),
            Loc.GetString("cmu-xeno-haze-shroud-others", ("xeno", ent.Owner)),
            ent.Owner,
            ent.Owner,
            PopupType.Medium);

        if (_net.IsClient)
            return;

        SpawnShroudCluster(ent, args.Target);
    }

    private void SpawnShroudCluster(Entity<CMUXenoSporeShroudComponent> ent, EntityCoordinates target)
    {
        var mapCoords = _transform.ToMapCoordinates(target);
        var gridUid = _transform.GetGrid(target);
        MapGridComponent? grid = null;
        if (gridUid != null)
            TryComp(gridUid.Value, out grid);

        var radius = Math.Max(0, ent.Comp.Radius);
        for (var dx = -radius; dx <= radius; dx++)
        {
            for (var dy = -radius; dy <= radius; dy++)
            {
                EntityCoordinates spawnCoords;
                if (gridUid != null && grid != null)
                {
                    var centerTile = _map.LocalToTile(gridUid.Value, grid, target);
                    var tileIdx = new Vector2i(centerTile.X + dx, centerTile.Y + dy);
                    if (_map.TryGetTileRef(gridUid.Value, grid, tileIdx, out var tileRef) &&
                        _turf.IsTileBlocked(tileRef, CollisionGroup.Impassable))
                    {
                        continue;
                    }

                    spawnCoords = _map.GridTileToLocal(gridUid.Value, grid, tileIdx);
                }
                else
                {
                    spawnCoords = new EntityCoordinates(target.EntityId, target.Position + new Vector2(dx, dy));
                }

                var cloud = Spawn(ent.Comp.CloudPrototype, spawnCoords);
                _hive.SetSameHive(ent.Owner, cloud);
            }
        }
    }

    private void OnCloudStartCollide(Entity<CMUPathogenHazeCloudComponent> ent, ref StartCollideEvent args)
    {
        if (!CanAffect(ent.Owner, args.OtherEntity))
            return;

        ent.Comp.ContactedEntities.Add(args.OtherEntity);

        if (_net.IsServer)
            ApplyCloudEffect(ent, args.OtherEntity);
    }

    private void OnCloudEndCollide(Entity<CMUPathogenHazeCloudComponent> ent, ref EndCollideEvent args)
    {
        ent.Comp.ContactedEntities.Remove(args.OtherEntity);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_net.IsClient)
            return;

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<CMUPathogenHazeCloudComponent>();
        while (query.MoveNext(out var uid, out var cloud))
        {
            if (now < cloud.NextTickAt)
                continue;

            cloud.NextTickAt = now + cloud.TickInterval;
            if (cloud.ContactedEntities.Count == 0)
                continue;

            cloud.ContactedEntities.RemoveWhere(target => TerminatingOrDeleted(target) || !CanAffect(uid, target));

            foreach (var victim in cloud.ContactedEntities)
                ApplyCloudEffect((uid, cloud), victim);
        }
    }

    private bool CanAffect(EntityUid cloud, EntityUid target)
    {
        if (!HasComp<InfectableComponent>(target))
            return false;

        if (HasComp<XenoComponent>(target) ||
            HasComp<CMUPathogenWalkerComponent>(target) ||
            HasComp<SynthComponent>(target))
        {
            return false;
        }

        if (_mobState.IsDead(target) || _hive.FromSameHiveOrAlly(cloud, target))
            return false;

        return true;
    }

    private void ApplyCloudEffect(Entity<CMUPathogenHazeCloudComponent> ent, EntityUid victim)
    {
        if (ent.Comp.BlindDuration > TimeSpan.Zero)
            _status.TryAddStatusEffect<RMCBlindedComponent>(victim, "Blinded", ent.Comp.BlindDuration, true);

        if (ent.Comp.SlowDuration > TimeSpan.Zero &&
            !_gasMask.IsBreathingInternals(victim) &&
            !_gasMask.TryGetWornSporeFilter(victim, out _))
        {
            _slow.TrySlowdown(victim, ent.Comp.SlowDuration, refresh: true);
        }
    }
}
