using Content.Server.Fluids.EntitySystems;
using Content.Shared.ActionBlocker;
using Content.Shared.CMU14.Vehicle.Aev;
using Content.Shared.Fluids.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Content.Shared._RMC14.Xenonids;
using Robust.Shared.Physics.Events;

namespace Content.Server.CMU14.Vehicle.Aev;

/// <summary>
/// Holding the trigger down on a firefighting line keeps it spraying: the client asks for each burst while the
/// button is held, and the nozzle's own use delay sets the pace.
/// </summary>
public sealed partial class CMUAevHoseSpraySystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private CMUAevSystem _aev = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SpraySystem _spray = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private ThrowingSystem _throwing = default!;

    public override void Initialize()
    {
        SubscribeNetworkEvent<CMUAevHoseSprayRequestEvent>(OnSprayRequest);
        SubscribeLocalEvent<CMUAevHoseNozzleComponent, AfterInteractEvent>(OnNozzleAfterInteract, before: [typeof(SpraySystem)]);
        SubscribeLocalEvent<CMUAevHoseJetComponent, StartCollideEvent>(OnJetCollide);
    }

    /// <summary>
    /// A narrowed jet knocks anyone it hits off their feet and washes them along with it. Xenos shrug it off,
    /// and whoever is working a hose braces against the jets.
    /// </summary>
    private void OnJetCollide(Entity<CMUAevHoseJetComponent> ent, ref StartCollideEvent args)
    {
        var target = args.OtherEntity;
        if (!HasComp<MobStateComponent>(target) ||
            _mobState.IsDead(target) ||
            HasComp<XenoComponent>(target) ||
            IsWorkingAHose(target) ||
            !ent.Comp.Hit.Add(target))
        {
            return;
        }

        // The jet is thrown along the spray, and throwing turns it to face its sprite, so its rotation isn't the way
        // it's going: take the direction from how it's actually moving.
        var velocity = args.OurBody.LinearVelocity;
        if (velocity.LengthSquared() < 0.0001f)
            return;

        var direction = velocity.Normalized();
        _stun.TryKnockdown(target, ent.Comp.Knockdown, refresh: true);
        _throwing.TryThrow(target, direction * ent.Comp.ThrowDistance, ent.Comp.ThrowSpeed, recoil: false, doSpin: false);
        _popup.PopupEntity(Loc.GetString("cmu-aev-hose-jet-hit"), target, target, PopupType.MediumCaution);
    }

    private bool IsWorkingAHose(EntityUid uid)
    {
        foreach (var held in _hands.EnumerateHeld(uid))
        {
            if (HasComp<CMUAevHoseNozzleComponent>(held))
                return true;
        }

        return false;
    }

    /// <summary>Clicking open water with the nozzle refills the vehicle's tank instead of spraying.</summary>
    private void OnNozzleAfterInteract(Entity<CMUAevHoseNozzleComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled)
            return;

        if (_aev.TryToggleDraft(ent, args.User, args.ClickLocation) || _aev.IsDrafting(ent))
            args.Handled = true;
    }

    private void OnSprayRequest(CMUAevHoseSprayRequestEvent ev, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } user ||
            !TryGetEntity(ev.Nozzle, out var nozzle) ||
            _hands.GetActiveItem(user) != nozzle ||
            !TryComp(nozzle, out CMUAevLineEndComponent? end) ||
            end.Kind != CMUAevLineKind.Hose ||
            !TryComp(nozzle, out SprayComponent? spray) ||
            !_actionBlocker.CanUseHeldEntity(user, nozzle.Value))
        {
            return;
        }

        var target = _transform.ToMapCoordinates(GetCoordinates(ev.Target));
        if (target.MapId != Transform(user).MapID)
            return;

        // Holding the button down on water, or with the nozzle down in it filling the tank, doesn't spray.
        if (_aev.IsDrafting(nozzle.Value) || _aev.IsWaterAt(target))
            return;

        _spray.Spray((nozzle.Value, spray), user, target);
    }
}
