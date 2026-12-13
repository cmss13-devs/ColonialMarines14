using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.CMU14.Vehicle;
using Content.Shared.CMU14.Vehicle.Aev;
using Content.Shared.CMU14.Vehicle.Open;
using Robust.Shared.Utility;

namespace Content.Shared._RMC14.Vehicle;

public sealed partial class HardpointSystem
{
    [Dependency] private SharedSolutionContainerSystem _cmuSolutions = default!;

    /// <summary>
    /// Adds how much fuel the vehicle has left to its condition readout: the fuel cell tank of tracked vehicles and
    /// aircraft, the fuel can tank of open vehicles, and the AEV's external service tank.
    /// </summary>
    private void CMUAppendFuel(FormattedMessage message, EntityUid vehicle)
    {
        if (TryComp(vehicle, out VehiclePowerSourceTankComponent? tank))
            CMUAppendFuelLine(message, "cmu-vehicle-condition-fuel", tank.Fuel, tank.MaxFuel);
        else if (TryComp(vehicle, out CMUVehicleFuelComponent? fuel) &&
                 _cmuSolutions.TryGetSolution(vehicle, fuel.Solution, out _, out var solution))
            CMUAppendFuelLine(message, "cmu-vehicle-condition-fuel", solution.Volume.Float(), solution.MaxVolume.Float());

        if (TryComp(vehicle, out CMUAevServiceComponent? service))
            CMUAppendFuelLine(message, "cmu-vehicle-condition-fuel-external", service.ExternalFuel, service.MaxExternalFuel);
    }

    private void CMUAppendFuelLine(FormattedMessage message, string loc, float current, float max)
    {
        var fraction = max > 0f ? Math.Clamp(current / max, 0f, 1f) : 0f;
        message.PushNewline();
        message.AddMarkupOrThrow(Loc.GetString(loc,
            ("color", GetHardpointIntegrityColor(fraction)),
            ("current", (int) MathF.Floor(current)),
            ("max", (int) MathF.Ceiling(max)),
            ("percent", (int) MathF.Round(fraction * 100f))));
    }
}
