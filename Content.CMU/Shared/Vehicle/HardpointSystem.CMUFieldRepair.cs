using Content.Shared.Containers.ItemSlots;

namespace Content.Shared._RMC14.Vehicle;

public sealed partial class HardpointSystem
{
    /// <summary>
    /// Field repair from a service vehicle: raises each damaged, still-working part by up to
    /// <paramref name="amount"/>, never past <paramref name="capFraction"/> of its current maximum.
    /// Destroyed parts and wrecked vehicles need a depot. Returns whether anything was repaired.
    /// </summary>
    public bool CMUFieldRepair(EntityUid vehicle, float amount, float capFraction)
    {
        if (_net.IsClient || amount <= 0f || IsWrecked(vehicle))
            return false;

        if (!TryComp<HardpointSlotsComponent>(vehicle, out var hardpoints) ||
            !TryComp<ItemSlotsComponent>(vehicle, out var itemSlots))
        {
            return false;
        }

        capFraction = Math.Clamp(capFraction, 0f, 1f);
        var changed = false;
        var wheelsChanged = false;
        foreach (var mounted in _topology.GetMountedSlots(vehicle, hardpoints, itemSlots))
        {
            if (mounted.Item is not { } item || !TryComp<HardpointIntegrityComponent>(item, out var integrity))
                continue;

            if (!CMUFieldRepairPart(item, integrity, amount, capFraction))
                continue;

            changed = true;
            wheelsChanged |= HasComp<VehicleWheelItemComponent>(item);
        }

        if (!changed)
            return false;

        if (wheelsChanged)
            _wheels.OnWheelDamaged(vehicle);

        RefreshVehicleFrameIntegrityFromHardpoints(vehicle, hardpoints, itemSlots);
        RefreshCanRun(vehicle);
        RefreshSupportModifiers(vehicle);
        RefreshVehicleArmorModifiers(vehicle);
        RefreshVehicleMechanicalFailureModifiers(vehicle);
        _lock.RefreshForcedOpen(vehicle);
        UpdateHardpointUi(vehicle);
        return true;
    }

    private bool CMUFieldRepairPart(EntityUid part, HardpointIntegrityComponent integrity, float amount, float capFraction)
    {
        if (integrity.Integrity <= 0f || integrity.MaxIntegrity <= 0f)
            return false;

        var cap = integrity.MaxIntegrity * capFraction;
        if (integrity.Integrity >= cap)
            return false;

        integrity.Integrity = MathF.Min(cap, integrity.Integrity + amount);
        Dirty(part, integrity);
        UpdateFrameDamageAppearance(part, integrity);
        RaiseIntegrityChanged(part);
        RefreshGunModifiers(part);
        return true;
    }
}
