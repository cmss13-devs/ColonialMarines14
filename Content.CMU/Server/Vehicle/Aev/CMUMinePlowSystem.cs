using Content.Shared._RMC14.Explosion;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.CMU14.Vehicle.Aev;
using Content.Shared.Popups;
using Content.Shared.Trigger.Systems;
using Content.Shared.Vehicle.Components;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Vehicle.Aev;

/// <summary>
/// A working plow sets off armed mines on the strip of ground just ahead of the hull while the vehicle drives forward,
/// so they go off in front of it instead of underneath. Each mine wears the plow down.
/// </summary>
public sealed partial class CMUMinePlowSystem : EntitySystem
{
    [Dependency] private CMUAevSystem _aev = default!;
    [Dependency] private HardpointSystem _hardpoints = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private TriggerSystem _trigger = default!;

    private readonly HashSet<Entity<RMCLandmineComponent>> _mines = new();

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<CMUMinePlowComponent, GridVehicleMoverComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var plow, out var mover, out var xform))
        {
            if (now < plow.NextCheck)
                continue;

            plow.NextCheck = now + plow.CheckInterval;

            // Only the front blade clears mines, so only when going forward.
            if (mover.CurrentSpeed <= 0f || mover.CurrentDirection == Vector2i.Zero || xform.MapUid == null)
                continue;

            if (!_aev.TryGetWorkingPlow(uid, out var plowUid))
                continue;

            var strip = _aev.GetStripAhead(uid, mover.CurrentDirection, plow.Reach);
            _mines.Clear();
            _lookup.GetEntitiesIntersecting(
                xform.MapID,
                strip,
                _mines,
                LookupFlags.Dynamic | LookupFlags.Static | LookupFlags.Sundries);

            foreach (var mine in _mines)
            {
                if (!mine.Comp.Armed || TerminatingOrDeleted(mine))
                    continue;

                _trigger.Trigger(mine, uid);
                _hardpoints.DamageHardpoint(uid, plowUid, plow.PlowWearPerMine);

                if (TryComp(uid, out VehicleComponent? vehicle) && vehicle.Operator is { } driver)
                    _popup.PopupCursor(Loc.GetString("cmu-aev-mine-plow-detonated"), driver, PopupType.MediumCaution);
            }
        }
    }
}
