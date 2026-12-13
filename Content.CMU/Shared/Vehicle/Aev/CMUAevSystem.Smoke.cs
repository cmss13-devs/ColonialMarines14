using System.Numerics;
using Content.Shared.Vehicle;
using Content.Shared.Vehicle.Components;
using Robust.Shared.Map;

namespace Content.Shared.CMU14.Vehicle.Aev;

public sealed partial class CMUAevSystem
{
    private void InitializeSmoke()
    {
        SubscribeLocalEvent<CMUAevSmokeComponent, VehicleOperatorSetEvent>(OnSmokeOperatorSet);
        SubscribeLocalEvent<CMUAevSmokeComponent, ComponentShutdown>(OnSmokeShutdown);
        SubscribeLocalEvent<VehicleOperatorComponent, CMUAevSmokeActionEvent>(OnSmokeAction);
    }

    private void OnSmokeOperatorSet(Entity<CMUAevSmokeComponent> ent, ref VehicleOperatorSetEvent args)
    {
        if (_net.IsClient)
            return;

        SwapDriverAction(ref ent.Comp.DriverAction, ent.Comp.Action, args.NewOperator);
    }

    private void OnSmokeShutdown(Entity<CMUAevSmokeComponent> ent, ref ComponentShutdown args)
    {
        if (_net.IsClient)
            return;

        SwapDriverAction(ref ent.Comp.DriverAction, ent.Comp.Action, null);
    }

    private void OnSmokeAction(Entity<VehicleOperatorComponent> ent, ref CMUAevSmokeActionEvent args)
    {
        if (args.Handled ||
            !TryGetDrivenVehicle(ent, args.Performer, out var vehicle, out CMUAevSmokeComponent? smoke) ||
            !TryComp(vehicle, out GridVehicleMoverComponent? mover))
        {
            return;
        }

        args.Handled = true;
        if (_net.IsClient)
            return;

        var xform = Transform(vehicle);
        var facing = mover.CurrentDirection;
        if (facing == Vector2i.Zero)
            facing = xform.LocalRotation.GetCardinalDir().ToIntVec();

        // Facing is in grid space; the screen is laid out in world space.
        var gridRotation = xform.GridUid is { } grid ? _transform.GetWorldRotation(grid) : Angle.Zero;
        var forward = gridRotation.RotateVec(new Vector2(facing.X, facing.Y));
        if (forward.LengthSquared() > 0f)
            forward = Vector2.Normalize(forward);

        var across = new Vector2(-forward.Y, forward.X);
        var center = _transform.GetWorldPosition(xform) + forward * smoke.Distance;

        _audio.PlayPvs(smoke.LaunchSound, vehicle);
        var clouds = Math.Max(1, smoke.Clouds);
        for (var i = 0; i < clouds; i++)
        {
            var offset = (i - (clouds - 1) / 2f) * smoke.Spacing;
            // Spawned onto the grid underneath, so the cloud spreads over its tiles.
            var position = new MapCoordinates(center + across * offset, xform.MapID);
            SpawnAtPosition(smoke.SmokePrototype, _transform.ToCoordinates(position));
        }

        _audio.PlayPvs(smoke.SmokeSound, vehicle);
        Popup(args.Performer, "cmu-aev-smoke-fired");
    }
}
