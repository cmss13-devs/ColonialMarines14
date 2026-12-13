using Content.Shared.CMU14.Vehicle.Flood;
using Content.Shared.Vehicle.Components;
using Content.Shared.Verbs;

namespace Content.Shared.CMU14.Vehicle.Aev;

/// <summary>
/// The AEV's tow cable: carry the hook from the back of the hull to another vehicle and clip it on, and that
/// vehicle is dragged along behind. A flooded vehicle pulled out of deep water drains as it goes.
/// </summary>
public sealed partial class CMUAevSystem
{
    [Dependency] private CMUVehicleFloodSystem _flood = default!;

    private static readonly Color TowCableColor = Color.FromHex("#3b3a36");

    private void InitializeTow()
    {
        SubscribeLocalEvent<CMUAevTowComponent, GetVerbsEvent<Verb>>(OnTowGetVerbs);
        SubscribeLocalEvent<CMUAevTowComponent, ComponentShutdown>(OnTowShutdown);
        SubscribeLocalEvent<CMUVehicleTowedComponent, ComponentShutdown>(OnTowedShutdown);
        SubscribeLocalEvent<CMUVehicleTowedComponent, GetVerbsEvent<Verb>>(OnTowedGetVerbs);
    }

    /// <summary>The hook can be taken off from the towed vehicle's end, too.</summary>
    private void OnTowedGetVerbs(Entity<CMUVehicleTowedComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanInteract ||
            args.Hands == null ||
            !TryComp(ent.Comp.TowedBy, out CMUAevTowComponent? tow) ||
            tow.Towed != ent.Owner ||
            !IsNearHull(ent, args.User, HookReach))
        {
            return;
        }

        var user = args.User;
        var tower = new Entity<CMUAevTowComponent>(ent.Comp.TowedBy, tow);
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("cmu-aev-tow-release-verb"),
            Icon = StowIcon,
            Act = () =>
            {
                if (!_net.IsClient)
                    UnhookTow(tower, user);
            },
        });
    }

    /// <summary>Unhooks the tow cable from the towed vehicle and hands the hook to <paramref name="user"/>.</summary>
    private void UnhookTow(Entity<CMUAevTowComponent> ent, EntityUid user)
    {
        if (ent.Comp.Towed is not { } towed ||
            ent.Comp.Cable is not { } cable ||
            !TryUnhookCableToHand(cable, user, ent.Comp.HookPrototype))
        {
            return;
        }

        ent.Comp.Towed = null;
        Dirty(ent);
        RemCompDeferred<CMUVehicleTowedComponent>(towed);
        _popup.PopupEntity(Loc.GetString("cmu-aev-tow-unhooked", ("target", towed)), user, user);
        if (TryComp(ent, out VehicleComponent? vehicle) && vehicle.Operator is { } driver)
            Popup(driver, "cmu-aev-tow-released");
    }

    private void OnTowGetVerbs(Entity<CMUAevTowComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        var user = args.User;
        if (ent.Comp.Towed is { } towed && args.CanInteract && args.Hands != null &&
            (IsNearHull(ent, user, HookReach) || IsNearHull(towed, user, HookReach)))
        {
            args.Verbs.Add(new Verb
            {
                Text = Loc.GetString("cmu-aev-tow-release-verb"),
                Icon = StowIcon,
                Act = () =>
                {
                    if (!_net.IsClient)
                        UnhookTow(ent, user);
                },
            });
            return;
        }

        AddReelVerb(ref args,
            ent,
            ent.Comp.Cable,
            CMUAevLineKind.Tow,
            "cmu-aev-tow-take-verb",
            "cmu-aev-tow-stow-verb",
            "cmu-aev-tow-in-use",
            () => TakeTowCable(ent, user));
    }

    private void OnTowShutdown(Entity<CMUAevTowComponent> ent, ref ComponentShutdown args)
    {
        if (_net.IsClient)
            return;

        if (ent.Comp.Towed is { } towed)
            RemCompDeferred<CMUVehicleTowedComponent>(towed);

        ent.Comp.Towed = null;
        RemoveCable(ref ent.Comp.Cable);
    }

    private void OnTowedShutdown(Entity<CMUVehicleTowedComponent> ent, ref ComponentShutdown args)
    {
        if (_net.IsClient ||
            !TryComp(ent.Comp.TowedBy, out CMUAevTowComponent? tow) ||
            tow.Towed != ent.Owner)
        {
            return;
        }

        tow.Towed = null;
        RemoveCable(ref tow.Cable);
        Dirty(ent.Comp.TowedBy, tow);
    }

    private void TakeTowCable(Entity<CMUAevTowComponent> ent, EntityUid user)
    {
        if (ent.Comp.Cable != null ||
            ent.Comp.Towed != null ||
            !TryRunOutCable(ent, user, ent.Comp.HookPrototype, CMUAevLineKind.Tow, ent.Comp.LineLength,
                TowCableColor, out var cable, out _))
        {
            return;
        }

        ent.Comp.Cable = cable;
        _popup.PopupEntity(Loc.GetString("cmu-aev-tow-taken"), user, user);
    }

    private void TryHookTow(Entity<CMUAevTowComponent> ent, EntityUid user, EntityUid target)
    {
        if (ent.Comp.Cable is not { } cable)
            return;

        if (!HasComp<GridVehicleMoverComponent>(target) ||
            HasComp<CMUVehicleTowedComponent>(target) ||
            TryComp(target, out CMUAevTowComponent? theirs) && theirs.Towed == ent.Owner)
        {
            _popup.PopupEntity(Loc.GetString("cmu-aev-tow-cannot-hook", ("target", target)), user, user);
            return;
        }

        if (!CanTowWeight(ent.Owner, target))
        {
            _popup.PopupEntity(Loc.GetString("cmu-aev-tow-too-heavy", ("vehicle", ent.Owner), ("target", target)), user, user);
            return;
        }

        var towed = EnsureComp<CMUVehicleTowedComponent>(target);
        towed.TowedBy = ent;
        Dirty(target, towed);

        ent.Comp.Towed = target;
        ent.Comp.NextTick = _timing.CurTime + ent.Comp.TickInterval;
        Dirty(ent);

        HookCable(cable, target);
        _audio.PlayPvs(ent.Comp.HookSound, target);
        _popup.PopupEntity(Loc.GetString("cmu-aev-tow-hooked", ("target", target)), user, user);
        if (TryComp(ent, out VehicleComponent? vehicle) && vehicle.Operator is { } driver)
            Popup(driver, "cmu-aev-tow-hooked-driver");
    }

    /// <summary>A vehicle tows nothing heavier than itself, and only heavy vehicles tow tracked ones.</summary>
    public bool CanTowWeight(EntityUid tower, EntityUid load)
    {
        var towerClass = GetTowClass(tower, out _);
        var loadClass = GetTowClass(load, out var tracked);
        if (tracked && towerClass != CMUVehicleTowClass.Heavy)
            return false;

        return loadClass <= towerClass;
    }

    public CMUVehicleTowClass GetTowClass(EntityUid vehicle, out bool tracked)
    {
        if (TryComp(vehicle, out CMUVehicleTowClassComponent? weight))
        {
            tracked = weight.Tracked;
            return weight.Class;
        }

        tracked = false;
        return CMUVehicleTowClass.Medium;
    }

    private void ReleaseTow(Entity<CMUAevTowComponent> ent, EntityUid? user, string message)
    {
        if (ent.Comp.Towed is { } towed)
            RemCompDeferred<CMUVehicleTowedComponent>(towed);

        ent.Comp.Towed = null;
        RemoveCable(ref ent.Comp.Cable);
        Dirty(ent);
        _audio.PlayPvs(ReelSound, ent);

        if (user != null)
            _popup.PopupEntity(Loc.GetString(message), user.Value, user.Value);

        if (TryComp(ent, out VehicleComponent? vehicle) && vehicle.Operator is { } driver)
            Popup(driver, message);
    }

    private void UpdateTow(TimeSpan now)
    {
        var query = EntityQueryEnumerator<CMUAevTowComponent>();
        while (query.MoveNext(out var uid, out var tow))
        {
            var ent = new Entity<CMUAevTowComponent>(uid, tow);
            if (tow.Towed == null)
            {
                if (tow.Cable is not { } carried)
                    continue;

                switch (UpdateCable(carried, out var carrier))
                {
                    case CableState.Dropped:
                        RemoveCable(ref tow.Cable);
                        _audio.PlayPvs(ReelSound, uid);
                        break;
                    case CableState.TooFar:
                        RemoveCable(ref tow.Cable);
                        _audio.PlayPvs(ReelSound, uid);
                        if (carrier != default)
                            _popup.PopupEntity(Loc.GetString("cmu-aev-line-end"), carrier, carrier);
                        break;
                }

                continue;
            }

            if (now < tow.NextTick)
                continue;

            var interval = tow.TickInterval;
            tow.NextTick = now + interval;

            var towed = tow.Towed.Value;
            if (TerminatingOrDeleted(towed) || !InServiceRange(uid, towed, tow.SnapGap))
            {
                ReleaseTow(ent, null, "cmu-aev-tow-snapped");
                continue;
            }

            // Out of the deep water, the water inside pours out through the open hatches as it is dragged along.
            if (!_flood.IsInDeepWater(towed))
                _flood.Drain(towed, tow.DrainPerSecond * (float) interval.TotalSeconds);
        }
    }
}
