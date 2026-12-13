using Content.Shared._RMC14.Vehicle;
using Content.Shared.CMU14.Destruction;
using Content.Shared.CMU14.Vehicle.Aev;
using Content.Shared.Damage.Components;
using Content.Shared.Tag;
using Content.Shared.Vehicle.Components;
using Robust.Shared.Prototypes;

namespace Content.Shared.Vehicle;

public sealed partial class GridVehicleMoverSystem
{
    private static readonly ProtoId<TagPrototype> CMUDemolitionWallTag = "Wall";

    /// <summary>
    /// For a vehicle with <see cref="CMUWallDemolitionComponent"/> hitting a wall, the most raw damage one smash tick
    /// may do, so pushing or ramming takes the timed amount and no less. Negative when it doesn't apply.
    /// A wall with no destruction threshold returns negative too and stays indestructible.
    /// </summary>
    private float CMUGetTimedWallTick(EntityUid vehicle, GridVehicleMoverComponent mover, EntityUid target, bool applyEffects)
    {
        // Thresholds are server-only.
        if (_net.IsClient ||
            !TryComp(vehicle, out CMUWallDemolitionComponent? demolition) ||
            !_tag.HasTag(target, CMUDemolitionWallTag))
        {
            return -1f;
        }

        CMUHintLowerBlade(vehicle);

        var query = new DestructionMomentumQueryEvent(target, 0f, 0f);
        RaiseLocalEvent(ref query);
        if (!query.HasRemovalThreshold || query.RemovalDamage <= 0f)
            return -1f;

        var reinforced = query.RemovalDamage > demolition.ReferenceDamage * demolition.ReinforcedRatio;
        var seconds = MathF.Max(1f, reinforced ? demolition.ReinforcedSeconds : demolition.WallSeconds);

        // The push skips the powered-demolition warmup, so damage spreads over the whole time.
        var tick = MathF.Max(0.01f, mover.WallSmashCooldown);
        var pushSeconds = MathF.Max(tick, seconds);

        // A worn plow works a little slower, never below 70%, and without a working plow it's 70% speed.
        var performance = TryGetFunctionalPlow(vehicle, out _, out var plowUid)
            ? Math.Clamp(_hardpoints.GetHardpointPerformanceMultiplier(plowUid), 0.7f, 1f)
            : 0.7f;

        var damage = query.RemovalDamage * tick / pushSeconds * performance;

        // Collision probes and ticks still on cooldown don't push, so they make no noise either.
        if (applyEffects && !IsWallSmashOnCooldown(vehicle, target))
            CMUWallPushFeedback((vehicle, demolition), target, query.RemovalDamage, damage, reinforced);

        return damage;
    }

    /// <summary>
    /// True when a demolition vehicle touches a wall with anything but its front: the wall holds, and the driver
    /// is told now and then to face it.
    /// </summary>
    private bool CMUWallNeedsFront(EntityUid vehicle, EntityUid target, bool frontImpact, bool applyEffects)
    {
        if (frontImpact ||
            !TryComp(vehicle, out CMUWallDemolitionComponent? demolition) ||
            !_tag.HasTag(target, CMUDemolitionWallTag))
        {
            return false;
        }

        var now = _timing.CurTime;
        if (applyEffects &&
            _net.IsServer &&
            now >= demolition.NextFrontHint &&
            TryComp(vehicle, out VehicleComponent? vehicleComp) &&
            vehicleComp.Operator is { } driver)
        {
            demolition.NextFrontHint = now + TimeSpan.FromSeconds(4);
            _popup.PopupCursor(Loc.GetString("cmu-aev-wall-push-front-only", ("wall", target)), driver);
        }

        return true;
    }

    /// <summary>
    /// Tells the driver the push is working: a popup when the blade bites, grinding and a progress readout while it
    /// pushes, and a crash when the wall gives way.
    /// </summary>
    private void CMUWallPushFeedback(
        Entity<CMUWallDemolitionComponent> vehicle,
        EntityUid wall,
        float removalDamage,
        float tickDamage,
        bool reinforced)
    {
        var demolition = vehicle.Comp;
        var now = _timing.CurTime;
        TryComp(vehicle, out VehicleComponent? vehicleComp);
        var driver = vehicleComp?.Operator;

        // Backing off for a moment starts a new push. The blade can touch several walls at once, so moving on to
        // another wall mid-push only changes the target and doesn't restart the feedback.
        if (now - demolition.LastPush > TimeSpan.FromSeconds(1.5))
        {
            demolition.Target = wall;
            demolition.NextFeedback = now + demolition.FeedbackInterval;
            _audio.PlayPvs(demolition.GrindSound, wall);
            if (driver != null)
            {
                _popup.PopupCursor(Loc.GetString(reinforced ? "cmu-aev-wall-push-start-reinforced" : "cmu-aev-wall-push-start",
                    ("wall", wall)), driver.Value, Content.Shared.Popups.PopupType.Medium);
            }
        }

        demolition.LastPush = now;
        demolition.Target = wall;

        var done = HasComp<DamageableComponent>(wall)
            ? _damageable.GetTotalDamage(wall).Float()
            : 0f;

        // This push finishes it.
        if (done + tickDamage >= removalDamage)
        {
            demolition.Target = null;
            _audio.PlayPvs(demolition.BreakSound, wall);
            if (driver != null)
            {
                _popup.PopupCursor(Loc.GetString("cmu-aev-wall-push-broken", ("wall", wall)),
                    driver.Value, Content.Shared.Popups.PopupType.MediumCaution);
            }

            return;
        }

        if (now < demolition.NextFeedback)
            return;

        demolition.NextFeedback = now + demolition.FeedbackInterval;
        _audio.PlayPvs(demolition.GrindSound, wall);
        if (driver != null)
        {
            var percent = (int) Math.Clamp(done / MathF.Max(1f, removalDamage) * 100f, 0f, 99f);
            _popup.PopupCursor(Loc.GetString("cmu-aev-wall-push-progress", ("percent", percent)), driver.Value);
        }
    }

    /// <summary>True when the vehicle has a raisable blade and it is up, so its plow does no work.</summary>
    private bool CMUIsBladeRaised(EntityUid vehicle)
    {
        return TryComp(vehicle, out CMUAevBladeComponent? blade) && !blade.Lowered;
    }

    /// <summary>Top speed multiplier for a lowered blade.</summary>
    private float CMUBladeSpeed(EntityUid vehicle)
    {
        return TryComp(vehicle, out CMUAevBladeComponent? blade) && blade.Lowered
            ? Math.Clamp(blade.LoweredSpeedMultiplier, 0f, 1f)
            : 1f;
    }

    private void CMUHintLowerBlade(EntityUid vehicle)
    {
        if (!TryComp(vehicle, out CMUAevBladeComponent? blade) || blade.Lowered)
            return;

        var now = _timing.CurTime;
        if (now < blade.NextRaisedHint ||
            !TryComp(vehicle, out VehicleComponent? vehicleComp) ||
            vehicleComp.Operator is not { } driver)
        {
            return;
        }

        blade.NextRaisedHint = now + TimeSpan.FromSeconds(4);
        _popup.PopupCursor(Loc.GetString("cmu-aev-blade-raised-hint"), driver);
    }

    /// <summary>
    /// True when the vehicle's blade is lowered and its plow still works: the plow takes ramming and crash impacts,
    /// so the vehicle itself takes no collision damage.
    /// </summary>
    private bool CMUPlowTakesImpact(EntityUid vehicle)
    {
        return TryComp(vehicle, out CMUAevBladeComponent? blade) &&
               blade.Lowered &&
               TryGetFunctionalPlow(vehicle, out _, out _);
    }
}
