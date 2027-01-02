using System.Linq;
using Content.Shared.CMU14.CIA;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.CIA;

public sealed partial class CMUCIACaseSystem : EntitySystem
{
    [Dependency] private SharedUserInterfaceSystem _ui = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedGunSystem _guns = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUCIACaseComponent, BoundUIOpenedEvent>(OnOpen);
        SubscribeLocalEvent<CMUCIACaseComponent, CMUCIAVendMessage>(OnBuy);
        SubscribeLocalEvent<CMUCIACaseComponent, InteractUsingEvent>(OnInsert);
        SubscribeLocalEvent<CMUCIACaseComponent, AfterInteractEvent>(OnExchange);
        SubscribeLocalEvent<CMUCIACaseComponent, CMUCIAToolDoAfterEvent>(OnConverted);
    }

    private void OnOpen(Entity<CMUCIACaseComponent> ent, ref BoundUIOpenedEvent args) => UpdateScreen(ent);

    private void UpdateScreen(Entity<CMUCIACaseComponent> ent)
    {
        _ui.SetUiState(ent.Owner, CMUCIACaseUi.Key, new CMUCIACaseState(ent.Comp.Points, ent.Comp.Capacity,
            ent.Comp.Goods.ToDictionary(pair => pair.Key.Id, pair => pair.Value)));
    }

    private void OnBuy(Entity<CMUCIACaseComponent> ent, ref CMUCIAVendMessage args)
    {
        if (_ui.IsUiOpen(ent.Owner, CMUCIACaseUi.Key, args.Actor))
            TryVend(ent, args.Actor, args.Product);
    }

    private bool TryVend(Entity<CMUCIACaseComponent> ent, EntityUid user, EntProtoId product)
    {
        if (!HasComp<HumanoidProfileComponent>(user) || !_interaction.InRangeUnobstructed(user, ent.Owner) ||
            !ent.Comp.Goods.TryGetValue(product, out var price) || price <= 0 || price > ent.Comp.Points ||
            _timing.CurTime < ent.Comp.NextVend)
            return false;

        ent.Comp.NextVend = _timing.CurTime + TimeSpan.FromSeconds(0.5);
        ent.Comp.Points -= price;
        var item = SpawnAtPosition(product, Transform(user).Coordinates);
        _hands.TryPickupAnyHand(user, item, animate: !ent.Comp.Covert);
        if (!ent.Comp.Covert)
        {
            _audio.PlayPvs(new SoundPathSpecifier("/Audio/_RMC14/Machines/vending.ogg"), ent.Owner);
            _popup.PopupEntity(Loc.GetString("cmu-cia-vended", ("item", item)), ent.Owner);
        }
        UpdateScreen(ent);
        return true;
    }

    private void OnInsert(Entity<CMUCIACaseComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !TryComp<CMUCIATokenComponent>(args.Used, out var token) ||
            !_hands.IsHolding(args.User, args.Used) || !HasComp<HumanoidProfileComponent>(args.User))
            return;
        args.Handled = true;
        var added = Math.Min(token.Points, ent.Comp.Capacity - ent.Comp.Points);
        if (added <= 0)
            return;
        token.Points -= added;
        ent.Comp.Points += added;
        if (token.Points == 0)
            QueueDel(args.Used);
        else
            EntityManager.System<MetaDataSystem>().SetEntityName(args.Used, Loc.GetString("cmu-cia-change", ("count", token.Points)));
        _popup.PopupEntity(Loc.GetString("cmu-cia-points", ("current", ent.Comp.Points), ("limit", ent.Comp.Capacity)), ent, args.User);
        UpdateScreen(ent);
    }

    private bool CanExchange(Entity<CMUCIACaseComponent> ent, EntityUid user, EntityUid mag, out EntProtoId result)
    {
        result = default;
        return HasComp<HumanoidProfileComponent>(user) && _hands.IsHolding(user, ent.Owner) &&
            !TerminatingOrDeleted(mag) && MetaData(mag).EntityPrototype is { } proto &&
            ent.Comp.Exchange.TryGetValue(proto.ID, out result) && _interaction.InRangeUnobstructed(user, mag) &&
            _guns.GetAmmoCapacity(mag) > 0 && _guns.GetAmmoCount(mag) == _guns.GetAmmoCapacity(mag);
    }

    private void OnExchange(Entity<CMUCIACaseComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } mag || !CanExchange(ent, args.User, mag, out _))
            return;
        args.Handled = _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, TimeSpan.FromSeconds(3),
            new CMUCIAToolDoAfterEvent(), ent, target: mag, used: ent)
        { BreakOnMove = true, BreakOnDamage = true, NeedHand = true });
    }

    private void OnConverted(Entity<CMUCIACaseComponent> ent, ref CMUCIAToolDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Target is not { } mag || !CanExchange(ent, args.User, mag, out var result))
            return;
        args.Handled = true;
        Del(mag);
        _hands.TryPickupAnyHand(args.User, SpawnAtPosition(result, Transform(args.User).Coordinates));
    }
}
