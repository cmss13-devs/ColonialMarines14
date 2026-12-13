using Content.Shared._RMC14.Chemistry;
using Content.Shared._RMC14.Water;
using Content.Shared.DoAfter;
using Content.Shared.Forensics.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Content.Shared.Verbs;
using Robust.Shared.Network;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;

namespace Content.Shared.CMU14.Item.Stain;

/// <summary>
/// Lets someone wash stains and forensic traces off themselves, what they wear and what they hold at a sink or in water,
/// and washes them off on its own when they are in water. How much gets washed depends on the water's depth,
/// and on whether they are lying in it.
/// </summary>
public sealed partial class CMUWaterWashSystem : EntitySystem
{
    private static readonly TimeSpan WashDelay = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan WadeCheckInterval = TimeSpan.FromSeconds(0.5);

    // Same tiers as RMC's wading footsteps: <= 4 shallow, <= 8 wading, above that deep.
    private const float ShallowDepth = 4;
    private const float WadingDepth = 8;

    private static readonly string[] ShallowSlots = [CMUItemStainSystem.ShoesSlot];

    private static readonly string[] WadingSlots =
    [
        CMUItemStainSystem.ShoesSlot,
        CMUItemStainSystem.JumpsuitSlot,
        CMUItemStainSystem.OuterClothingSlot,
    ];

    private static readonly string[] SubmergedSlots =
    [
        CMUItemStainSystem.ShoesSlot,
        CMUItemStainSystem.JumpsuitSlot,
        CMUItemStainSystem.OuterClothingSlot,
        CMUItemStainSystem.GlovesSlot,
        CMUItemStainSystem.MaskSlot,
        CMUItemStainSystem.HeadSlot,
    ];

    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private CMUItemStainSystem _stains = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private RMCWaterSystem _water = default!;

    private TimeSpan _nextWadeCheck;

    public override void Initialize()
    {
        SubscribeLocalEvent<RMCSinkWaterComponent, GetVerbsEvent<Verb>>(OnSinkVerbs);
        SubscribeLocalEvent<RMCWaterComponent, GetVerbsEvent<Verb>>(OnWaterVerbs);
        SubscribeLocalEvent<RMCSinkWaterComponent, CMUWaterWashDoAfterEvent>(OnWashDoAfter);
        SubscribeLocalEvent<RMCWaterComponent, CMUWaterWashDoAfterEvent>(OnWashDoAfter);
    }

    private void OnSinkVerbs(Entity<RMCSinkWaterComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        AddWashVerb(ent, ref args);
    }

    private void OnWaterVerbs(Entity<RMCWaterComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        // Water under a catwalk can't be reached.
        if (!_water.IsActiveWater(ent.Owner, args.User, ent.Comp))
            return;

        AddWashVerb(ent, ref args);
    }

    private void AddWashVerb(EntityUid source, ref GetVerbsEvent<Verb> args)
    {
        // Always offered, so whether it shows never gives away hidden forensic traces.
        if (!args.CanAccess || !args.CanInteract || !HasComp<InventoryComponent>(args.User))
            return;

        var user = args.User;
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("cmu-water-wash-verb"),
            Act = () => StartWash(user, source),
        });
    }

    private void StartWash(EntityUid user, EntityUid source)
    {
        var doAfter = new DoAfterArgs(EntityManager, user, WashDelay, new CMUWaterWashDoAfterEvent(), source, source)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        };

        _doAfter.TryStartDoAfter(doAfter);
    }

    private void OnWashDoAfter<T>(Entity<T> ent, ref CMUWaterWashDoAfterEvent args) where T : IComponent
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;
        Wash(args.User, SubmergedSlots, includeHeldAndBody: true);
        _popup.PopupClient(Loc.GetString("cmu-water-wash-done", ("source", ent.Owner)), args.User, args.User);
    }

    public override void Update(float frameTime)
    {
        // Stain and forensic changes are server-authoritative.
        if (_net.IsClient)
            return;

        var time = _timing.CurTime;
        if (time < _nextWadeCheck)
            return;

        _nextWadeCheck = time + WadeCheckInterval;

        var query = EntityQueryEnumerator<InventoryComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (!_water.IsOnWater(uid) || !_water.CanSubmerge(uid) ||
                !_water.TryGetWaterSurface(uid, out _, out var depth, out var covered) || covered)
            {
                continue;
            }

            // Standing up, shallow water only reaches the boots and wading water the legs and body.
            // Deep water, or lying, knocked down or unconscious in any water, washes everything.
            if (_standing.IsDown(uid) || depth > WadingDepth)
                Wash(uid, SubmergedSlots, includeHeldAndBody: true);
            else if (depth > ShallowDepth)
                Wash(uid, WadingSlots, includeHeldAndBody: false);
            else
                Wash(uid, ShallowSlots, includeHeldAndBody: false);
        }
    }

    /// <summary>
    /// Washes stains and forensic traces off the given worn slots, and off held items and the body itself
    /// if <paramref name="includeHeldAndBody"/>.
    /// </summary>
    private void Wash(EntityUid wearer, IReadOnlyList<string> slots, bool includeHeldAndBody)
    {
        foreach (var slot in slots)
        {
            if (_inventory.TryGetSlotEntity(wearer, slot, out var item))
                WashEntity(item.Value);
        }

        if (!includeHeldAndBody)
            return;

        foreach (var held in _hands.EnumerateHeld(wearer))
        {
            WashEntity(held);
        }

        ClearForensics(wearer);
    }

    private void WashEntity(EntityUid uid)
    {
        _stains.TryClean(uid);
        ClearForensics(uid);
    }

    /// <summary>
    /// Clears what the forensic cleaning do-after clears, plus cleaning-product residue, and dirties only on a change.
    /// </summary>
    private void ClearForensics(EntityUid uid)
    {
        if (_net.IsClient || !TryComp<ForensicsComponent>(uid, out var forensics))
            return;

        var changed = false;
        changed |= ClearSet(forensics.Fingerprints);
        changed |= ClearSet(forensics.Fibers);
        changed |= ClearSet(forensics.Residues);
        if (forensics.CanDnaBeCleaned)
            changed |= ClearSet(forensics.DNAs);

        if (changed)
            Dirty(uid, forensics);
    }

    private static bool ClearSet(HashSet<string> set)
    {
        if (set.Count == 0)
            return false;

        set.Clear();
        return true;
    }
}

[Serializable, NetSerializable]
public sealed partial class CMUWaterWashDoAfterEvent : SimpleDoAfterEvent;
