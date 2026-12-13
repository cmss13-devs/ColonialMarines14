using Content.Shared._RMC14.Xenonids;
using Content.Shared.CMU14.Vehicle.Open;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.IdentityManagement;
using Content.Shared.Popups;
using Content.Shared.Vehicle.Components;
using Robust.Shared.Map;

namespace Content.Shared.Vehicle;

/// <summary>
/// Riders on top of a vehicle hold on with a free hand. Without one they are thrown off as soon as it moves.
/// Xenos cling on with their claws and only come off when it crashes into something, which throws everyone off.
/// </summary>
public sealed partial class VehicleRideSurfaceSystem
{
    [Dependency] private SharedHandsSystem _cmuHands = default!;

    /// <summary>Slowest crash, as a fraction of the vehicle's top speed, that throws everyone off the top.</summary>
    private const float CMUCrashThrowSpeed = 0.25f;

    private readonly List<EntityUid> _cmuThrowBuffer = new();

    private void CMUInitializeThrowOff()
    {
        SubscribeLocalEvent<VehicleRideSurfaceComponent, CMUVehicleCrashedEvent>(OnCMUVehicleCrashed);
    }

    /// <summary>Throws a rider off a moving vehicle when they have no free hand to hold on with.</summary>
    private bool CMUTryThrowOffMoving(
        VehicleRideSurfaceComponent surface,
        RideSurfaceTransform current,
        Entity<VehicleRideSurfaceRiderComponent> rider,
        TransformComponent riderXform)
    {
        if (!_net.IsServer ||
            HasComp<XenoComponent>(rider) ||
            _cmuHands.CountFreeHands(rider.Owner) > 0)
        {
            return false;
        }

        CMUThrowOff(surface, current, rider, riderXform, "cmu-vehicle-ride-thrown-no-grip");
        return true;
    }

    private void OnCMUVehicleCrashed(Entity<VehicleRideSurfaceComponent> ent, ref CMUVehicleCrashedEvent args)
    {
        if (!_net.IsServer ||
            args.Speed < CMUCrashThrowSpeed ||
            !_ridersByVehicle.TryGetValue(ent, out var riders) ||
            riders.Count == 0)
        {
            return;
        }

        var current = GetRideSurfaceTransform(Transform(ent));
        if (current.MapId == MapId.Nullspace)
            return;

        _cmuThrowBuffer.Clear();
        _cmuThrowBuffer.AddRange(riders);
        foreach (var uid in _cmuThrowBuffer)
        {
            if (!TryComp(uid, out VehicleRideSurfaceRiderComponent? rider) ||
                rider.Vehicle != ent.Owner ||
                !_transformQuery.TryComp(uid, out var riderXform))
            {
                continue;
            }

            CMUThrowOff(ent.Comp, current, (uid, rider), riderXform, "cmu-vehicle-ride-thrown-crash");
        }

        _cmuThrowBuffer.Clear();
    }

    /// <summary>Puts the rider down off the nearest edge, knocked down.</summary>
    private void CMUThrowOff(
        VehicleRideSurfaceComponent surface,
        RideSurfaceTransform current,
        Entity<VehicleRideSurfaceRiderComponent> rider,
        TransformComponent riderXform,
        string message)
    {
        var position = _transform.GetMapCoordinates((rider.Owner, riderXform)).Position;
        if (TryGetClimbDownPosition(surface, current, position, out var landing))
            _transform.SetMapCoordinates((rider.Owner, riderXform), new MapCoordinates(landing, current.MapId));

        _popup.PopupEntity(Loc.GetString(message),
            Loc.GetString(message + "-others", ("user", Identity.Entity(rider.Owner, EntityManager))),
            rider.Owner,
            rider.Owner,
            PopupType.MediumCaution);

        FallOffSurface(rider, surface);
    }
}
