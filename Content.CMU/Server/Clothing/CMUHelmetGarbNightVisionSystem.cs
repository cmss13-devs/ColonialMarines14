using Content.Shared._RMC14.NightVision;
using Content.Shared._RMC14.Scoping;
using Content.Shared.CMU14.Clothing;
using Content.Shared.CMU14.CIA;
using Content.Shared.Actions;
using Content.Shared.Power;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Content.Shared.PowerCell;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Clothing;

/// <summary>
///     Turns a helmet's night vision goggles on for the helmet's wearer while they're pulled down, and off again when
///     they're pushed up, taken out of the helmet, or the helmet comes off.
/// </summary>
public sealed class CMUHelmetGarbNightVisionSystem : EntitySystem
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(0.25);

    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private ItemToggleSystem _itemToggle = default!;
    [Dependency] private SharedNightVisionSystem _nightVision = default!;
    [Dependency] private SharedScopeSystem _scope = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedBatterySystem _battery = default!;
    [Dependency] private MetaDataSystem _meta = default!;

    [Dependency] private PowerCellSystem _cells = default!;

    private TimeSpan _nextCheck;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUHelmetGarbNightVisionComponent, ItemToggledEvent>(OnToggled);
        SubscribeLocalEvent<CMUCIABinocularComponent, CMUCIAToggleNVGEvent>(OnAction);
        SubscribeLocalEvent<CMUCIABinocularComponent, EntGotRemovedFromContainerMessage>(OnRemoved);
        SubscribeLocalEvent<CMUCIABinocularComponent, BatteryStateChangedEvent>(OnChargeChanged);
        SubscribeLocalEvent<CMUCIABinocularComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnChargeChanged(Entity<CMUCIABinocularComponent> ent, ref BatteryStateChangedEvent args)
    {
        if (args.NewState == BatteryState.Empty)
            _itemToggle.TryDeactivate(ent.Owner);
    }

    private void OnAction(Entity<CMUCIABinocularComponent> ent, ref CMUCIAToggleNVGEvent args)
    {
        if (args.Handled || !TryComp(ent, out CMUHelmetGarbNightVisionComponent? garb) ||
            Wearer((ent, garb)) != args.Performer || _battery.GetCharge(ent.Owner) <= 0)
            return;

        args.Handled = _itemToggle.Toggle(ent.Owner, args.Performer, predicted: false);
    }

    private void OnRemoved(Entity<CMUCIABinocularComponent> ent, ref EntGotRemovedFromContainerMessage args)
    {
        UpdateAction(ent, null);
    }

    private void OnShutdown(Entity<CMUCIABinocularComponent> ent, ref ComponentShutdown args)
    {
        UpdateAction(ent, null);
    }

    private void UpdateAction(Entity<CMUCIABinocularComponent> ent, EntityUid? wearer)
    {
        var device = ent.Comp;
        if (device.Wearer != wearer)
        {
            if (device.Wearer is { } old && !TerminatingOrDeleted(old))
                _actions.RemoveAction(old, device.ActionEntity);
            device.Wearer = null;
            device.LastCharge = -1;
            if (wearer is { } user && _actions.AddAction(user, ref device.ActionEntity, "CMUCIAActionNVG", ent.Owner))
                device.Wearer = user;
        }

        if (device.Wearer == null || device.ActionEntity is not { } action || TerminatingOrDeleted(action))
            return;
        _actions.SetToggled(action, _itemToggle.IsActivated(ent.Owner));
        _actions.SetEnabled(action, _battery.GetCharge(ent.Owner) > 0);
        var level = (int) Math.Ceiling(_battery.GetChargeLevel(ent.Owner) * 100);
        if (device.LastCharge == level)
            return;
        device.LastCharge = level;
        _meta.SetEntityName(action, Loc.GetString("cmu-cia-nvg-charge", ("charge", level)));
    }

    private void OnToggled(Entity<CMUHelmetGarbNightVisionComponent> ent, ref ItemToggledEvent args)
    {
        if (HasComp<CMUCIABinocularComponent>(ent))
        {
            _cells.SetDrawEnabled(ent.Owner, args.Activated);
            _battery.RefreshChargeRate(ent.Owner);
            if (args.Activated && _battery.GetCharge(ent.Owner) <= 0)
            {
                _itemToggle.TryDeactivate(ent.Owner);
                return;
            }
        }

        if (TryComp(ent, out NightVisionItemComponent? nightVision))
            Refresh(ent, nightVision);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (now < _nextCheck)
            return;

        _nextCheck = now + CheckInterval;

        var query = EntityQueryEnumerator<CMUHelmetGarbNightVisionComponent, NightVisionItemComponent>();
        while (query.MoveNext(out var uid, out var garb, out var nightVision))
        {
            Refresh((uid, garb), nightVision);
        }
    }

    private void Refresh(Entity<CMUHelmetGarbNightVisionComponent> ent, NightVisionItemComponent nightVision)
    {
        var holder = Wearer(ent);
        if (TryComp(ent, out CMUCIABinocularComponent? device))
            UpdateAction((ent, device), holder);
        var wearer = _itemToggle.IsActivated(ent.Owner) && (device == null || _battery.GetCharge(ent.Owner) > 0) ? holder : null;
        if (nightVision.User == wearer)
            return;

        if (nightVision.User is { } previous)
        {
            StopPoweredScope(previous);
            _nightVision.DisableNightVisionItem((ent, nightVision), previous);
        }

        if (wearer is { } user)
        {
            StopPoweredScope(user);
            _nightVision.EnableNightVisionItem((ent, nightVision), user);
        }
    }

    // A powered scope saves the underlying vision state. Restore it before the helmet changes that state.
    private void StopPoweredScope(EntityUid wearer)
    {
        if (TryComp(wearer, out ScopingComponent? scoping) &&
            scoping.Scope is { } optic &&
            TryComp(optic, out NightVisionItemComponent? vision) &&
            vision.User == wearer &&
            TryComp(optic, out ScopeComponent? scope))
        {
            _scope.Unscope((optic, scope));
        }
    }

    /// <summary>Whoever has the helmet these goggles are in on their head.</summary>
    private EntityUid? Wearer(Entity<CMUHelmetGarbNightVisionComponent> ent)
    {
        if (!_container.TryGetContainingContainer(ent.Owner, out var helmetStorage))
            return null;

        var helmet = helmetStorage.Owner;
        if (!_container.TryGetContainingContainer(helmet, out var slot) || slot.ID != ent.Comp.Slot)
            return null;

        return slot.Owner;
    }
}
