using System.Numerics;
using Content.Shared.CMU14.Vehicle.Aev;
using Content.Shared.CMU14.Vehicle.Flood;
using Content.Shared.Vehicle.Components;

namespace Content.Shared.Vehicle;

public sealed partial class GridVehicleMoverSystem
{
    [Dependency] private CMUVehicleFloodSystem _cmuFlood = default!;

    /// <summary>
    /// For a vehicle on a tow cable whose tower has pulled the cable taut, the direction it is dragged in.
    /// </summary>
    private bool CMUTryGetTowInput(EntityUid uid, EntityUid movementGrid, out Vector2i direction)
    {
        direction = Vector2i.Zero;
        if (!TryComp(uid, out CMUVehicleTowedComponent? towed) ||
            TerminatingOrDeleted(towed.TowedBy) ||
            !TryComp(towed.TowedBy, out CMUAevTowComponent? tow))
        {
            return false;
        }

        var xform = Transform(uid);
        var towerXform = Transform(towed.TowedBy);
        if (xform.MapID != towerXform.MapID)
            return false;

        var mine = lookup.GetWorldAABB(uid, xform);
        var theirs = lookup.GetWorldAABB(towed.TowedBy, towerXform);
        var dx = MathF.Max(0f, MathF.Max(mine.Left - theirs.Right, theirs.Left - mine.Right));
        var dy = MathF.Max(0f, MathF.Max(mine.Bottom - theirs.Top, theirs.Bottom - mine.Top));
        if (dx * dx + dy * dy <= tow.TowGap * tow.TowGap)
            return false;

        // Head for the tower along whichever grid axis the gap is widest.
        var delta = theirs.Center - mine.Center;
        var local = (-transform.GetWorldRotation(movementGrid)).RotateVec(delta);
        direction = MathF.Abs(local.X) >= MathF.Abs(local.Y)
            ? new Vector2i(MathF.Sign(local.X), 0)
            : new Vector2i(0, MathF.Sign(local.Y));

        return direction != Vector2i.Zero;
    }

    /// <summary>Being towed overrides the towed vehicle's own drivetrain, dead engine or not.</summary>
    private bool CMUIsTowed(EntityUid uid)
    {
        return HasComp<CMUVehicleTowedComponent>(uid);
    }

    /// <summary>
    /// Top speed multiplier for a vehicle bogged down in deep water, or towing another: slower with a load as heavy
    /// as itself, slower again when that load is full of water or still in deep water.
    /// </summary>
    private float CMUWaterSpeed(EntityUid uid)
    {
        var speed = _cmuFlood.GetSpeedMultiplier(uid);
        if (!TryComp(uid, out CMUAevTowComponent? tow) || tow.Towed is not { } load || TerminatingOrDeleted(load))
            return speed;

        var towing = tow.TowSpeed;
        if (CMUTowClass(load) >= CMUTowClass(uid))
            towing *= tow.FullLoadSpeed;

        if (TryComp(load, out CMUVehicleFloodComponent? flood) && flood.Stage != CMUVehicleFloodStage.Dry)
            towing *= tow.FloodedLoadSpeed;

        if (_cmuFlood.IsInDeepWater(load))
            towing *= tow.DeepWaterLoadSpeed;

        return speed * Math.Clamp(towing, 0.1f, 1f);
    }

    private CMUVehicleTowClass CMUTowClass(EntityUid vehicle)
    {
        return TryComp(vehicle, out CMUVehicleTowClassComponent? weight)
            ? weight.Class
            : CMUVehicleTowClass.Medium;
    }
}
