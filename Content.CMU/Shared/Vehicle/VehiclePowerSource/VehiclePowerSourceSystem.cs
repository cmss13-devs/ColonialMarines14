using Content.Shared._RMC14.Power;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Actions;
using Content.Shared.CMU14.Blackfoot;
using Content.Shared.CMU14.Vehicle.Open;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Vehicle.Components;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared.CMU14.Vehicle;

public sealed partial class VehiclePowerSourceSharedSystem : EntitySystem
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private CMUVehicleEngineSwitchSystem _engineSwitch = default!;
    [Dependency] private HardpointSystem _hardpoints = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private Content.Shared.Popups.SharedPopupSystem _popup = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private Content.Shared.Vehicle.Systems.VehicleSystem _vehicleSystem = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<VehiclePowerSourceTankComponent, VehicleRefuelAttemptEvent>(RefuelFueltank);
        SubscribeLocalEvent<VehiclePowerSourceTankComponent, VehicleRefuelDoAfterEvent>(OnRefuelComplete);
        SubscribeLocalEvent<VehiclePowerSourceTankComponent, InteractUsingEvent>(OnTankInteractUsing, before: [typeof(HardpointSlotSystem)]);
    }

    public void ProcessFuel(Entity<VehiclePowerSourceTankComponent> tank, float frameTime)
    {
        if (tank.Comp.Fuel <= 0 || !TryComp(tank, out VehiclePowerSourceDrainComponent? drain))
            return;

        var rate = GetEngineDrain(tank, drain);
        if (TryComp(tank, out VehiclePowerSourceStatesComponent? status))
        {
            rate *= status.PowerSourceTankState switch
            {
                VehiclePowerSourceTankState.Patched => drain.LeakPatched,
                VehiclePowerSourceTankState.Leaking => drain.LeakLeaking,
                VehiclePowerSourceTankState.Torn => drain.LeakTorn,
                VehiclePowerSourceTankState.Ruptured => drain.LeakRuptured,
                VehiclePowerSourceTankState.Gone => drain.LeakGone,
                _ => drain.LeakNormal,
            };
        }

        if (_hardpoints.HasHardpointFailure(tank.Owner, VehicleHardpointFailure.FuelLeak))
            rate += drain.FuelLeakDrain;

        var rateChanged = rate != tank.Comp.LastDrainRate;
        tank.Comp.LastDrainRate = rate;
        if (rate <= 0 && !rateChanged)
            return;

        var previousFuel = tank.Comp.Fuel;
        tank.Comp.Fuel = MathF.Max(0f, previousFuel - rate * frameTime);
        PublishLevels(tank, previousFuel, tank.Comp.Battery, rateChanged);
        if (tank.Comp.Fuel > 0)
            return;

        if (TryComp(tank, out VehicleMovementModeComponent? mode) && mode.Enabled)
            SwitchEngine(tank);

        var ev = new VehicleFuelDepletedEvent();
        RaiseLocalEvent(tank.Owner, ref ev);
    }

    private float GetEngineDrain(EntityUid vehicle, VehiclePowerSourceDrainComponent drain)
    {
        if (TryComp(vehicle, out BlackfootFlightComponent? flight))
        {
            return flight.State switch
            {
                BlackfootFlightState.Idling or BlackfootFlightState.TakingOff => drain.IdleFuelDrain,
                BlackfootFlightState.Flight => drain.ActiveFuelDrain,
                BlackfootFlightState.VTOL or BlackfootFlightState.Landing => drain.OverdriveFuelDrain,
                _ => 0f,
            };
        }

        if (!TryComp(vehicle, out VehicleMovementModeComponent? mode) || !mode.Enabled)
            return 0f;

        if (!TryComp(vehicle, out GridVehicleMoverComponent? mover) || !mover.IsMoving || mover.IsPushMove)
            return drain.IdleFuelDrain;

        return mode.MoveMode switch
        {
            VehicleMovementStateList.SlowestStandard or VehicleMovementStateList.SlowStandard => drain.ReducedFuelDrain,
            VehicleMovementStateList.Standard or VehicleMovementStateList.FastStandard => drain.ActiveFuelDrain,
            _ => drain.OverdriveFuelDrain,
        };
    }

    // Simulate every tick. Publish displayed percentage changes, endpoints and rate transitions
    // immediately, and sample the exact amount once a second for gauges between those changes.
    public void PublishLevels(Entity<VehiclePowerSourceTankComponent> tank, float previousFuel,
        float previousBattery, bool force = false)
    {
        if (!force && _timing.CurTime < tank.Comp.NextLevelUpdate &&
            !DisplayChanged(previousFuel, tank.Comp.Fuel, tank.Comp.MaxFuel) &&
            !DisplayChanged(previousBattery, tank.Comp.Battery, tank.Comp.MaxBattery))
            return;

        tank.Comp.NextLevelUpdate = _timing.CurTime + TimeSpan.FromSeconds(1);
        Dirty(tank);
    }

    private static bool DisplayChanged(float previous, float current, float max)
    {
        return previous != current && (previous <= 0 || current <= 0 || previous >= max || current >= max ||
            max > 0 && MathF.Round(previous / max * 100f) != MathF.Round(current / max * 100f));
    }

    public void SwitchEngine(Entity<VehiclePowerSourceTankComponent> tank)
    {
        if (_net.IsClient || !TryComp(tank, out VehicleComponent? vehicle) ||
            !TryComp(tank, out VehicleMovementModeComponent? mode))
            return;

        var enabled = !mode.Enabled && tank.Comp.Fuel > 0 &&
            !(TryComp(tank, out HardpointIntegrityComponent? hull) && hull.MaxIntegrity > 0 && hull.Integrity <= 0);

        // A drowned or waterlogged engine won't turn over.
        if (enabled)
        {
            var attempt = new Content.Shared.CMU14.Vehicle.Flood.CMUVehicleEngineStartAttemptEvent();
            RaiseLocalEvent(tank.Owner, ref attempt);
            if (attempt.Cancelled)
            {
                if (attempt.Reason is { } reason && vehicle.Operator is { } crew)
                    _popup.PopupCursor(Loc.GetString(reason), crew, Content.Shared.Popups.PopupType.MediumCaution);

                return;
            }
        }
        if (mode.Enabled == enabled)
            return;

        mode.Enabled = enabled;
        Dirty(tank.Owner, mode);
        if (vehicle.Operator is { } driver &&
            TryComp(driver, out VehicleMovementActionHolderComponent? holder) &&
            holder.Action3 is { } engineAction)
            _actions.SetToggled(engineAction, enabled);

        if (TryComp(tank, out CMUVehicleEngineSoundComponent? sound))
            _engineSwitch.SetSwitched((tank.Owner, sound), enabled);

        _vehicleSystem.RefreshCanRun((tank.Owner, vehicle));
    }

    /// <summary>A tank that runs on fuel cans is filled by using a fuel can on the vehicle, and turns fuel cells away.</summary>
    private void OnTankInteractUsing(Entity<VehiclePowerSourceTankComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !ent.Comp.FuelCans)
            return;

        if (HasComp<RMCFusionCellComponent>(args.Used))
        {
            args.Handled = true;
            _popup.PopupClient(Loc.GetString("cmu-vehicle-fuel-cells-unsupported"), ent, args.User);
            return;
        }

        if (!_solutions.TryGetSolution(args.Used, ent.Comp.CanSolution, out _, out var contents))
            return;

        args.Handled = true;
        var available = contents.GetTotalPrototypeQuantity(ent.Comp.FuelReagent).Float();
        if (available <= 0f)
        {
            _popup.PopupClient(Loc.GetString("cmu-vehicle-fuel-can-empty"), ent, args.User);
            return;
        }

        var room = ent.Comp.MaxFuel - ent.Comp.Fuel;
        if (room < 1f)
        {
            _popup.PopupClient(Loc.GetString("cmu-vehicle-fuel-full"), ent, args.User);
            return;
        }

        var amount = MathF.Min(available, room);
        var doAfter = new DoAfterArgs(
            EntityManager,
            args.User,
            TimeSpan.FromSeconds(MathF.Max(1f, amount / MathF.Max(ent.Comp.PourRate, 0.01f))),
            new VehicleRefuelDoAfterEvent(),
            ent.Owner,
            ent.Owner,
            args.Used)
        {
            BreakOnMove = true,
            NeedHand = true,
            BlockDuplicate = true,
        };

        if (_doAfter.TryStartDoAfter(doAfter))
            _audio.PlayPredicted(new SoundPathSpecifier("/Audio/Effects/refill.ogg"), ent, args.User);
    }

    private void RefuelFueltank(Entity<VehiclePowerSourceTankComponent> fueltank, ref VehicleRefuelAttemptEvent args)
    {
        var doAfter = new DoAfterArgs(
            EntityManager,
            args.user,
            TimeSpan.FromSeconds(4),
            new VehicleRefuelDoAfterEvent(),
            fueltank.Owner,
            fueltank.Owner,
            args.fuel_cell)
        {
            BreakOnMove = true,
            NeedHand = true,
            BlockDuplicate = true,
        };

        _doAfter.TryStartDoAfter(doAfter);
    }

    private void OnRefuelComplete(
        Entity<VehiclePowerSourceTankComponent> fueltank,
        ref VehicleRefuelDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Used is not { } cell)
            return;

        if (fueltank.Comp.FuelCans)
        {
            args.Handled = true;
            PourFuelCan(fueltank, cell);
            return;
        }

        if (!HasComp<RMCFusionCellComponent>(cell))
            return;

        args.Handled = true;

        if (_net.IsClient)
            return;

        var newFuel = Math.Clamp(fueltank.Comp.Fuel + 1000f, 0f, fueltank.Comp.MaxFuel);

        if (newFuel <= fueltank.Comp.Fuel)
            return;

        fueltank.Comp.Fuel = newFuel;
        Dirty(fueltank.Owner, fueltank.Comp);
        QueueDel(cell);
        var refuel_audio = new SoundPathSpecifier("/Audio/Effects/refill.ogg");
        _audio.PlayPvs(refuel_audio, fueltank.Owner);
    }

    /// <summary>Pours what the fuel can holds into the tank, as much as fits.</summary>
    private void PourFuelCan(Entity<VehiclePowerSourceTankComponent> tank, EntityUid can)
    {
        if (_net.IsClient ||
            !_solutions.TryGetSolution(can, tank.Comp.CanSolution, out var canSolution, out _))
        {
            return;
        }

        var room = tank.Comp.MaxFuel - tank.Comp.Fuel;
        if (room <= 0f)
            return;

        var moved = _solutions.RemoveReagent(canSolution.Value, tank.Comp.FuelReagent.Id, FixedPoint2.New(room)).Float();
        if (moved <= 0f)
            return;

        var before = tank.Comp.Fuel;
        tank.Comp.Fuel = MathF.Min(tank.Comp.MaxFuel, before + moved);
        Dirty(tank);
        PublishLevels(tank, before, tank.Comp.Battery, force: true);
        if (TryComp(tank, out VehicleComponent? vehicle))
            _vehicleSystem.RefreshCanRun((tank.Owner, vehicle));
    }
}
