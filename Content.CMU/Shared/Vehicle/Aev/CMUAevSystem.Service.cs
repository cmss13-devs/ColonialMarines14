using Content.Shared.Examine;
using Content.Shared.Vehicle;
using Content.Shared.Vehicle.Components;
using Content.Shared.Verbs;

namespace Content.Shared.CMU14.Vehicle.Aev;

public sealed partial class CMUAevSystem
{
    [Dependency] private VehiclePowerSourceSharedSystem _powerSource = default!;
    [Dependency] private Content.Shared.Vehicle.Systems.VehicleSystem _vehicles = default!;

    private enum RefuelResult : byte
    {
        Refueled,
        TargetFull,
        NoFuelToSpare,
    }

    private void InitializeService()
    {
        SubscribeLocalEvent<CMUAevServiceComponent, ComponentShutdown>(OnServiceShutdown);
        SubscribeLocalEvent<CMUAevServiceComponent, GetVerbsEvent<Verb>>(OnServiceGetVerbs);
        SubscribeLocalEvent<CMUAevServiceComponent, ExaminedEvent>(OnServiceExamined);
        SubscribeLocalEvent<CMUVehicleServicedComponent, GetVerbsEvent<Verb>>(OnServicedGetVerbs);
    }

    private void OnServiceExamined(Entity<CMUAevServiceComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString("cmu-aev-service-fuel-examine",
            ("fuel", (int) ent.Comp.ExternalFuel),
            ("max", (int) ent.Comp.MaxExternalFuel)));
    }

    /// <summary>The coupling can be taken off from the serviced vehicle's end, too.</summary>
    private void OnServicedGetVerbs(Entity<CMUVehicleServicedComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanInteract ||
            args.Hands == null ||
            ent.Comp.ServicedBy == ent.Owner ||
            !TryComp(ent.Comp.ServicedBy, out CMUAevServiceComponent? service) ||
            service.Linked != ent.Owner ||
            !IsNearHull(ent, args.User, HookReach))
        {
            return;
        }

        var user = args.User;
        var aev = new Entity<CMUAevServiceComponent>(ent.Comp.ServicedBy, service);
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("cmu-aev-service-disconnect-verb"),
            Icon = StowIcon,
            Act = () =>
            {
                if (!_net.IsClient)
                    UncoupleService(aev, user);
            },
        });
    }

    /// <summary>Takes the coupling off the serviced vehicle and hands it to <paramref name="user"/>.</summary>
    private void UncoupleService(Entity<CMUAevServiceComponent> ent, EntityUid user)
    {
        if (ent.Comp.Linked is not { } target ||
            ent.Comp.Cable is not { } cable ||
            !TryUnhookCableToHand(cable, user, ent.Comp.CouplingPrototype))
        {
            return;
        }

        ent.Comp.Linked = null;
        Dirty(ent);
        RemCompDeferred<CMUVehicleServicedComponent>(target);
        _popup.PopupEntity(Loc.GetString("cmu-aev-service-uncoupled", ("target", target)), user, user);
    }

    private static readonly Color ServiceLineColor = Color.FromHex("#2a2a2e");

    private void OnServiceGetVerbs(Entity<CMUAevServiceComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        var user = args.User;
        if (ent.Comp.Linked is { } linked && args.CanInteract && args.Hands != null &&
            (IsNearHull(ent, user, HookReach) || IsNearHull(linked, user, HookReach)))
        {
            args.Verbs.Add(new Verb
            {
                Text = Loc.GetString("cmu-aev-service-disconnect-verb"),
                Icon = StowIcon,
                Act = () =>
                {
                    if (!_net.IsClient)
                        UncoupleService(ent, user);
                },
            });
            return;
        }

        AddReelVerb(ref args,
            ent,
            ent.Comp.Cable,
            CMUAevLineKind.Service,
            "cmu-aev-service-take-verb",
            "cmu-aev-service-stow-verb",
            "cmu-aev-service-in-use",
            () => TakeServiceLine(ent, user));
    }

    private void TakeServiceLine(Entity<CMUAevServiceComponent> ent, EntityUid user)
    {
        if (ent.Comp.Cable != null ||
            !TryRunOutCable(ent, user, ent.Comp.CouplingPrototype, CMUAevLineKind.Service, ent.Comp.Range,
                ServiceLineColor, out var cable, out _))
        {
            return;
        }

        ent.Comp.Cable = cable;
        _popup.PopupEntity(Loc.GetString("cmu-aev-service-taken"), user, user);
    }

    private void OnServiceShutdown(Entity<CMUAevServiceComponent> ent, ref ComponentShutdown args)
    {
        if (_net.IsClient)
            return;

        RemoveCable(ref ent.Comp.Cable);
        if (ent.Comp.Linked is { } linked && !TerminatingOrDeleted(linked))
            RemCompDeferred<CMUVehicleServicedComponent>(linked);

        ent.Comp.Linked = null;
    }

    /// <summary>
    /// Couples the service line someone carried over onto <paramref name="target"/>. Both engines must be off.
    /// </summary>
    private bool TryCoupleService(Entity<CMUAevServiceComponent> ent, EntityUid user, EntityUid target)
    {
        if (IsEngineOn(ent))
        {
            _popup.PopupEntity(Loc.GetString("cmu-aev-service-own-engine"), user, user);
            return false;
        }

        var self = target == ent.Owner;
        if (!self && _hardpoints.IsWrecked(target))
        {
            _popup.PopupEntity(Loc.GetString("cmu-aev-service-wrecked", ("target", target)), user, user);
            return false;
        }

        if (!self && IsEngineOn(target))
        {
            _popup.PopupEntity(Loc.GetString("cmu-aev-service-target-engine", ("target", target)), user, user);
            return false;
        }

        ent.Comp.Linked = target;
        ent.Comp.NextTick = _timing.CurTime + ent.Comp.TickInterval;
        Dirty(ent);

        var serviced = EnsureComp<CMUVehicleServicedComponent>(target);
        serviced.ServicedBy = ent;
        Dirty(target, serviced);

        _popup.PopupEntity(Loc.GetString(self ? "cmu-aev-service-connected-self" : "cmu-aev-service-connected",
            ("target", target)), user, user);
        return true;
    }

    private void UpdateService(TimeSpan now)
    {
        var query = EntityQueryEnumerator<CMUAevServiceComponent>();
        while (query.MoveNext(out var uid, out var service))
        {
            if (service.Linked == null && service.Cable is { } carried)
            {
                switch (UpdateCable(carried, out var carrier))
                {
                    case CableState.Dropped:
                        RemoveCable(ref service.Cable);
                        _audio.PlayPvs(ReelSound, uid);
                        break;
                    case CableState.TooFar:
                        RemoveCable(ref service.Cable);
                        _audio.PlayPvs(ReelSound, uid);
                        if (carrier != default)
                            _popup.PopupEntity(Loc.GetString("cmu-aev-line-end"), carrier, carrier);
                        break;
                }

                continue;
            }

            if (service.Linked is not { } target || now < service.NextTick)
                continue;

            service.NextTick = now + service.TickInterval;
            var ent = (uid, service);

            if (TerminatingOrDeleted(target) || !InServiceRange(uid, target, service.Range) ||
                !IsCableHookedTo(service.Cable, target))
            {
                Disconnect(ent, "cmu-aev-service-out-of-range");
                continue;
            }

            if (IsEngineOn(uid) || IsEngineOn(target))
            {
                Disconnect(ent, "cmu-aev-service-engine-on");
                continue;
            }

            var seconds = (float) service.TickInterval.TotalSeconds;
            var refuel = TryRefuel(uid, target, service, seconds);
            // Coupled back onto itself, the line only moves fuel from the external tank into the engine's.
            var repaired = target != uid &&
                           _hardpoints.CMUFieldRepair(target, service.RepairPerSecond * seconds, service.RepairCapFraction);
            if (refuel == RefuelResult.Refueled || repaired)
                continue;

            Disconnect(ent, refuel == RefuelResult.NoFuelToSpare
                ? "cmu-aev-service-done-no-fuel"
                : "cmu-aev-service-done");
        }
    }

    /// <summary>Moves fuel from this vehicle's external tank to the target's engine tank, which may be its own.</summary>
    private RefuelResult TryRefuel(EntityUid source, EntityUid target, CMUAevServiceComponent service, float seconds)
    {
        // Wheeled vehicles keep their fuel as the fuel can's own liquid.
        if (TryComp(target, out Content.Shared.CMU14.Vehicle.Open.CMUVehicleFuelComponent? canFuel))
            return TryRefuelSolution(source, target, canFuel, service, seconds);

        if (!TryComp(target, out VehiclePowerSourceTankComponent? targetTank) ||
            targetTank.Fuel >= targetTank.MaxFuel)
        {
            return RefuelResult.TargetFull;
        }

        var amount = MathF.Min(service.RefuelPerSecond * seconds,
            MathF.Min(service.ExternalFuel, targetTank.MaxFuel - targetTank.Fuel));
        if (amount <= 0f)
            return RefuelResult.NoFuelToSpare;

        var targetBefore = targetTank.Fuel;
        service.ExternalFuel -= amount;
        Dirty(source, service);
        targetTank.Fuel += amount;
        _powerSource.PublishLevels((target, targetTank), targetBefore, targetTank.Battery, force: true);
        return RefuelResult.Refueled;
    }

    private RefuelResult TryRefuelSolution(
        EntityUid source,
        EntityUid target,
        Content.Shared.CMU14.Vehicle.Open.CMUVehicleFuelComponent fuel,
        CMUAevServiceComponent service,
        float seconds)
    {
        if (!_solutions.TryGetSolution(target, fuel.Solution, out var tankEnt, out var tank) ||
            tank.AvailableVolume <= Content.Shared.FixedPoint.FixedPoint2.Zero)
        {
            return RefuelResult.TargetFull;
        }

        var amount = MathF.Min(service.RefuelPerSecond * seconds, MathF.Min(service.ExternalFuel, tank.AvailableVolume.Float()));
        if (amount <= 0f)
            return RefuelResult.NoFuelToSpare;

        if (!_solutions.TryAddReagent(tankEnt.Value, fuel.Reagent.Id, amount, out var accepted) && accepted <= 0)
            return RefuelResult.TargetFull;

        service.ExternalFuel -= accepted.Float();
        Dirty(source, service);
        if (TryComp(target, out VehicleComponent? vehicle))
            _vehicles.RefreshCanRun((target, vehicle));

        return RefuelResult.Refueled;
    }

    private void Disconnect(Entity<CMUAevServiceComponent> ent, string message)
    {
        var target = ent.Comp.Linked;
        ent.Comp.Linked = null;
        Dirty(ent);

        if (target != null && !TerminatingOrDeleted(target.Value))
            RemCompDeferred<CMUVehicleServicedComponent>(target.Value);

        if (ent.Comp.Cable != null)
        {
            RemoveCable(ref ent.Comp.Cable);
            _audio.PlayPvs(ReelSound, ent);
        }

        if (target == null)
            return;

        // Tell the crews of both vehicles.
        if (TryComp(ent, out VehicleComponent? vehicle) && vehicle.Operator is { } driver)
            Popup(driver, message);

        _popup.PopupEntity(Loc.GetString(message), ent);
    }

    private bool InServiceRange(EntityUid source, EntityUid target, float range)
    {
        var sourceXform = Transform(source);
        var targetXform = Transform(target);
        return sourceXform.MapID == targetXform.MapID &&
               HullGap(_lookup.GetWorldAABB(source, sourceXform), _lookup.GetWorldAABB(target, targetXform)) <= range;
    }

    private static float HullGap(Box2 a, Box2 b)
    {
        var dx = MathF.Max(0f, MathF.Max(a.Left - b.Right, b.Left - a.Right));
        var dy = MathF.Max(0f, MathF.Max(a.Bottom - b.Top, b.Bottom - a.Top));
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    private bool IsEngineOn(EntityUid vehicle)
    {
        return TryComp(vehicle, out VehicleMovementModeComponent? mode) && mode.Enabled;
    }
}
