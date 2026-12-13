using Content.Shared.Vehicle;
using Content.Shared.Vehicle.Components;

namespace Content.Shared.CMU14.Vehicle.Aev;

public sealed partial class CMUAevSystem
{
    private void InitializeBlade()
    {
        SubscribeLocalEvent<CMUAevBladeComponent, VehicleOperatorSetEvent>(OnBladeOperatorSet);
        SubscribeLocalEvent<CMUAevBladeComponent, ComponentShutdown>(OnBladeShutdown);
        SubscribeLocalEvent<VehicleOperatorComponent, CMUAevToggleBladeActionEvent>(OnToggleBladeAction);
    }

    private void OnBladeOperatorSet(Entity<CMUAevBladeComponent> ent, ref VehicleOperatorSetEvent args)
    {
        if (_net.IsClient)
            return;

        SwapDriverAction(ref ent.Comp.DriverAction, ent.Comp.Action, args.NewOperator);
        if (ent.Comp.DriverAction is { } action)
            _actions.SetToggled(action, ent.Comp.Lowered);
    }

    private void OnBladeShutdown(Entity<CMUAevBladeComponent> ent, ref ComponentShutdown args)
    {
        if (_net.IsClient)
            return;

        SwapDriverAction(ref ent.Comp.DriverAction, ent.Comp.Action, null);
    }

    private void OnToggleBladeAction(Entity<VehicleOperatorComponent> ent, ref CMUAevToggleBladeActionEvent args)
    {
        if (args.Handled ||
            !TryGetDrivenVehicle(ent, args.Performer, out var vehicle, out CMUAevBladeComponent? blade))
        {
            return;
        }

        args.Handled = true;
        if (_net.IsClient)
            return;

        SetBladeLowered((vehicle, blade), !blade.Lowered, args.Performer);
    }

    public void SetBladeLowered(Entity<CMUAevBladeComponent> ent, bool lowered, EntityUid? driver)
    {
        if (_net.IsClient || ent.Comp.Lowered == lowered)
            return;

        ent.Comp.Lowered = lowered;
        Dirty(ent);

        if (ent.Comp.DriverAction is { } action)
            _actions.SetToggled(action, lowered);

        _audio.PlayPvs(ent.Comp.ToggleSound, ent);
        if (driver != null)
            Popup(driver.Value, lowered ? "cmu-aev-blade-lowered" : "cmu-aev-blade-raised");
    }
}
