using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._RMC14.Atmos;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Heatshield;
using Content.Shared._RMC14.Xenonids.Leap;
using Content.Shared._RMC14.Xenonids.Lunge;
using Content.Shared._RMC14.Xenonids.Rest;
using Content.Shared._RMC14.Xenonids.Spray;
using Content.Shared.ActionBlocker;
using Content.Shared.Atmos.Components;
using Content.Shared.Interaction;
using Content.Shared.Whitelist;
using Content.Shared.DoAfter;
using Content.Shared.Stunnable;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server.CMU14.Xenomorphs.Runner;

public sealed partial class CMURunnerCombatComponent
{
    public TimeSpan NextFireCheck;
    public TimeSpan? BurnDeadline;
    public bool MovingFromFire;
    public MapCoordinates? LastShooter;
    public TimeSpan LastShotAt, RollUntil;
    public float LastShotDamage;
    public string? FireResponse;
}

public sealed partial class CMURunnerCombatSystem
{
    [Dependency] private FlammableSystem _nativeFire = default!;

    [Dependency] private ActionBlockerSystem _fireActions = default!;
    [Dependency] private EntityWhitelistSystem _fireWhitelist = default!;

    // A player-controlled patient may have no AI component. Keep the
    // incoming spray reservation only for the lifetime of this burn.
    private readonly Dictionary<EntityUid, TimeSpan> _incomingSprays = new();

    private void OnBurnEnded(Entity<OnFireComponent> ent, ref ComponentShutdown args)
    {
        _incomingSprays.Remove(ent.Owner);
        if (!TryComp<CMURunnerCombatComponent>(ent.Owner, out var brain)) return;
        brain.BurnDeadline = null;
        brain.MovingFromFire = false;
        brain.NextFireCheck = default;
    }

    private bool SevereFire(EntityUid uid) => DangerousBurn(uid, out _, out _);

    private bool DangerousBurn(EntityUid uid, out double tick, out float remaining)
    {
        tick = 0;
        remaining = float.MaxValue;
        if (!TryComp<FlammableComponent>(uid, out var burning) || !burning.OnFire ||
            !TryComp<OnFireComponent>(uid, out var fire) || HasComp<XenoHeatshieldComponent>(uid)) return false;

        // Mirror the two paths in FlammableSystem before damage mitigation.
        var baseDamage = burning.Damage.GetTotal().Float();
        if (fire.Intensity <= 0 || fire.Duration <= 0)
            tick = baseDamage * burning.FireStacks;
        else
        {
            tick = FlammableSystem.XenoBurnTickScale(fire.Intensity, burning.FireStacks, fire.Duration) * baseDamage / 2;
            if (TryComp<SteppingOnFireComponent>(uid, out var standing))
                tick *= 2 * standing.StandingDamageScale;
        }
        if (_thresholds.TryGetIncapThreshold(uid, out var hp))
            remaining = hp.Value.Float() - _damage.GetTotalDamage(uid).Float();
        return tick >= 6 || tick * 2 >= remaining * .1;
    }

    private bool RespondToFire(EntityUid uid, CMURunnerCombatComponent brain, TimeSpan now)
    {
        if (HasComp<XenoLeapingComponent>(uid) || HasComp<XenoActiveLungeComponent>(uid)) return false;
        if (now < brain.RollUntil && HasComp<StunnedComponent>(uid)) return true;
        if (now < brain.NextFireCheck) return brain.MovingFromFire;
        brain.NextFireCheck = now + TimeSpan.FromSeconds(.2);
        brain.MovingFromFire = false;
        var onFlames = HasComp<SteppingOnFireComponent>(uid);
        var dangerous = DangerousBurn(uid, out var tick, out var remaining);
        if (dangerous || onFlames && tick > 0)
        {
            if (HasComp<StunnedComponent>(uid)) return true;
            if (brain.RestingInCover) LeaveRest(uid, brain);
            var position = _xform.GetMapCoordinates(uid);
            var gun = brain.LastShooter;
            if (gun is not {} shot || now - brain.LastShotAt > TimeSpan.FromSeconds(1.5) ||
                shot.MapId != position.MapId || HasBallisticCover(shot, position))
                gun = null;

            // The native roll pins us in place. Spend at most a short,
            // non-renewing window reaching safety, even if the enemy moves.
            var incoming = gun == null ? 0 : Math.Max(brain.LastShotDamage, IncomingRate(brain.IncomingHits, now));
            var pin = Comp<FlammableComponent>(uid).ResistTime.TotalSeconds;
            var exposed = incoming * pin > tick;
            brain.BurnDeadline ??= now + TimeSpan.FromSeconds(1.2);
            var canWait = now < brain.BurnDeadline && tick * 2 + incoming * .35 < remaining * .45;
            if (gun != null && canWait)
                SwipeInPassing(uid, brain, CompOrNull<CMUCasteCoordinationComponent>(uid), now, retreat: true);
            if ((onFlames && (!dangerous || now < brain.BurnDeadline) || canWait && exposed) &&
                SeekRollSite(uid, brain, gun, onFlames))
                return true;

            if (!dangerous) return false;
            // An accepted spray is only a temporary reservation.
            if (canWait && _incomingSprays.GetValueOrDefault(uid) > now)
            {
                brain.FireResponse = "Incoming ally spray";
                return false;
            }
            var deadlineReached = now >= brain.BurnDeadline;
            if (!_nativeFire.Resist(uid)) return false;
            brain.RollUntil = Comp<FlammableComponent>(uid).ResistCompleteTime ?? now;
            _flames.DoStopDropRollAnimation(uid);
            _steering.Unregister(uid);
            CountAbility(brain, "StopDropRoll");
            brain.FireResponse = gun == null ? "Roll in safety" :
                deadlineReached ? "Roll after reaching the escape deadline" :
                canWait ? "Roll without a safe step" : "Emergency roll";
            brain.PlanReason = brain.FireResponse;
            if (gun != null) brain.PendingIncidents |= XenoIncident.RollUnderFire;
            return true;
        }
        brain.BurnDeadline = null;

        if (HasComp<ActiveDoAfterComponent>(uid) || HasComp<StunnedComponent>(uid) ||
            HasComp<XenoRestingComponent>(uid) || brain.Disengaging || brain.EscapePoint != null ||
            TryComp<CMUCasteCoordinationComponent>(uid, out var a) && (a.Withdrawing || a.Bombarding)) return false;

        var patter = CompOrNull<FirePatterComponent>(uid);
        var canPat = patter != null && now >= patter.LastPat + patter.Cooldown;
        var spray = CompOrNull<XenoSprayAcidComponent>(uid);
        if (!canPat && spray == null) return false;

        var here = _xform.GetMapCoordinates(uid);
        var range = Math.Max(SharedInteractionSystem.InteractionRange, spray?.Range ?? 0);
        EntityUid? sprayTarget = null;
        foreach (var ally in _lookup.GetEntitiesInRange<OnFireComponent>(here, range))
        {
            var id = ally.Owner;
            if (uid == id || !HasComp<XenoComponent>(id) || !_mob.IsAlive(id) ||
                !_coordinationHive.FromSameHive(uid, id) || !SevereFire(id) ||
                !Comp<FlammableComponent>(id).CanExtinguish) continue;

            // A pat can finish a burn without spending plasma. If it takes
            // several pats, a ready spray can intervene during the cooldown.
            if (canPat && TryPatAlly(uid, id, patter!))
            {
                CountAbility(brain, "PatFire");
                brain.PlanReason = "Pat out a burning hive mate with an empty hand";
                return true;
            }
            if (sprayTarget == null && spray != null && _incomingSprays.GetValueOrDefault(id) <= now &&
                _interaction.InRangeUnobstructed(uid, id, spray.Range) &&
                !HasBallisticCover(here, _xform.GetMapCoordinates(id)))
                sprayTarget = id;
        }

        if (sprayTarget is not {} target || spray == null || !TryComp<CMUCasteCombatComponent>(uid, out var kit))
            return false;
        foreach (var action in kit.Attacks.Keys)
        {
            if (action.Id is not ("ActionXenoSprayAcid" or "ActionXenoSprayAcidBoiler" or
                "ActionXenoSprayAcidPraetorian" or "ActionXenoSprayAcidWarden") ||
                !TryCasteAction(uid, brain, target, action.Id, _xform.GetMoverCoordinates(target))) continue;
            var distance = Vector2.Distance(here.Position, _xform.GetWorldPosition(target));
            _incomingSprays[target] = now + spray.DoAfter + spray.Delay * Math.Ceiling(distance) + TimeSpan.FromSeconds(.5);
            brain.PlanReason = "Spray acid to extinguish a burning ally";
            return true;
        }
        return false;
    }

    private bool TryPatAlly(EntityUid uid, EntityUid target, FirePatterComponent patter)
    {
        if (!HasComp<CanBeFirePattedComponent>(target) || _fireWhitelist.IsWhitelistPass(patter.Blacklist, target) ||
            !_interaction.InRangeUnobstructed(uid, target) || !_fireActions.CanComplexInteract(uid) ||
            !_fireActions.CanInteract(uid, target)) return false;

        var original = _casteHands.GetActiveHand(uid);
        var harm = _combat.IsInCombatMode(uid);
        try
        {
            foreach (var hand in _casteHands.EnumerateHands(uid))
            {
                if (_casteHands.TryGetHeldItem(uid, hand, out _)) continue;
                if (hand != original && !_casteHands.TrySetActiveHand(uid, hand)) continue;
                if (harm) _combat.SetInCombatMode(uid, false);
                var previous = patter.LastPat;
                _interaction.InteractHand(uid, target);
                return patter.LastPat > previous;
            }
            return false;
        }
        finally
        {
            if (harm) _combat.SetInCombatMode(uid, true);
            if (_casteHands.GetActiveHand(uid) != original) _casteHands.TrySetActiveHand(uid, original);
        }
    }

    private bool SeekRollSite(EntityUid uid, CMURunnerCombatComponent brain, MapCoordinates? gun, bool onFlames)
    {
        var here = _xform.GetMoverCoordinates(uid);
        if (!TryComp<MapGridComponent>(here.EntityId, out var map)) return false;
        var (layer, mask) = _physics.GetHardCollision(uid);
        var posts = NearbyPosts(uid, here);
        EntityCoordinates? best = null;
        var score = float.MaxValue;
        var origin = _xform.ToMapCoordinates(here);
        var radius = onFlames ? 1 : 2;
        for (var x = -radius; x <= radius; x++)
        for (var y = -radius; y <= radius; y++)
        {
            if (x == 0 && y == 0) continue;
            var tile = here.Position.Floored() + new Vector2i(x, y);
            var floor = new EntityCoordinates(here.EntityId, tile.X + .5f, tile.Y + .5f);
            var cost = Vector2.Distance(here.Position, floor.Position) + Crowding(posts, floor.Position);
            var end = _xform.ToMapCoordinates(floor);
            if (gun is {} rifle && !HasBallisticCover(rifle, end))
            {
                // On burning ground any cold tile is useful. In a gun
                // lane only buy time for cover or a step away from it.
                var gain = Vector2.Distance(end.Position, rifle.Position) - Vector2.Distance(origin.Position, rifle.Position);
                if (!onFlames && gain < .8f) continue;
                cost += 8 - gain * .7f;
            }
            if (cost >= score || !ClearReturnStep(uid, here, floor, layer, mask)) continue;
            var hot = false;
            var delta = floor.Position - here.Position;
            var steps = (int) MathF.Ceiling(delta.Length() * 4);
            for (var n = 1; n <= steps && !hot; n++)
            {
                var cell = (here.Position + delta * (n / (float) steps)).Floored();
                if (cell == here.Position.Floored()) continue;
                foreach (var id in _exitMaps.GetAnchoredEntities(here.EntityId, map, cell))
                    if (HasComp<TileFireComponent>(id)) hot = true;
            }
            if (hot) continue;
            score = cost;
            best = floor;
        }
        if (best is not {} exit) return false;
        Move(uid, exit, .12f, immediate: true);
        brain.MovingFromFire = true;
        brain.FireResponse = onFlames ? "Leave burning floor" : "Get out of the rifle lane before rolling";
        brain.PlanReason = brain.FireResponse;
        return true;
    }
}
