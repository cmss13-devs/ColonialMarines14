using Content.Server.Humanoid;
using Content.Server.Mind;
using Content.Server.CMU14.Weapons.Ranged;
using Content.Server.Ghost.Roles.Components;
using Content.Server._RMC14.Language.Systems;
using Content.Shared._RMC14.Atmos;
using Content.Shared._RMC14.Clothing;
using Content.Shared._RMC14.Damage;
using Content.Shared._RMC14.Language.Components;
using Content.Shared._RMC14.Pulling;
using Content.Shared._RMC14.Stamina;
using Content.Shared._RMC14.StatusEffect;
using Content.Shared._RMC14.Synth;
using Content.Shared._RMC14.TacticalMap;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.Parasite;
using Content.Shared._RMC14.Xenonids.Pheromones;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Body;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Chat;
using Content.Shared.CMU14.Medical.Anatomy.BodyParts.Events;
using Content.Shared.CMU14.Medical.Anatomy.Organs.Eyes;
using Content.Shared.CMU14.Medical.Injuries.Pain;
using Content.Shared.CMU14.Xenomorphs.Pathogen.MycotoxinInject;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Walker;
using Content.Shared.CMU14.Yautja;
using Content.Shared.Examine;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.IdentityManagement;
using Content.Shared.Inventory;
using Content.Shared.Jittering;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.NPC.Prototypes;
using Content.Shared.NPC.Systems;
using Content.Shared.Popups;
using Content.Shared.Prying.Components;
using Content.Shared.Radio.Components;
using Content.Shared.Rejuvenate;
using Content.Shared.StatusEffectNew;
using Content.Shared.Whitelist;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Xenomorphs.Pathogen.Walker;

public sealed partial class CMUPathogenWalkerSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private NpcFactionSystem _faction = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedXenoHiveSystem _hive = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedBodySystem _body = default!;
    [Dependency] private SharedJitteringSystem _jitter = default!;
    [Dependency] private StatusEffectsSystem _status = default!;
    [Dependency] private RMCStatusEffectSystem _rmcStatus = default!;
    [Dependency] private MovementSpeedModifierSystem _movementSpeed = default!;
    [Dependency] private LanguageSystem _language = default!;
    [Dependency] private ISharedPlayerManager _player = default!;
    [Dependency] private MindSystem _mind = default!;
    [Dependency] private HumanoidOrganAppearanceSystem _humanoidAppearance = default!;
    [Dependency] private CMUHostileIFFSystem _hostileIFF = default!;
    [Dependency] private CMUPathogenWalkerSharedSystem _walkerShared = default!;
    [Dependency] private SharedXenoPheromonesSystem _pheromones = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private SharedRMCDamageableSystem _rmcDamageable = default!;
    [Dependency] private SharedRMCFlammableSystem _flammable = default!;

    private TimeSpan _nextPheromoneSync;
    private static readonly TimeSpan PheromoneSyncInterval = TimeSpan.FromSeconds(1);
    private const float RecoveryHealPerMultPerSecond = 1f;

    private static readonly ProtoId<NpcFactionPrototype> WalkerFaction = "CMU14PathogenWalker";
    private static readonly TimeSpan DefaultMaxCorpseDeadTime = TimeSpan.FromMinutes(10);

    private static readonly string[] StrippedSlots =
    {
        "id",
        "gloves",
        "eyes",
        "mask",
        "back",
        "ears",
        "ears2",
    };

    private static readonly string[] PainStatusEffects =
    {
        "StatusEffectCMUPainMild",
        "StatusEffectCMUPainModerate",
        "StatusEffectCMUPainSevere",
        "StatusEffectCMUPainShock",
    };

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUWalkerCapacityEvent>(OnCheckCapacity);
        SubscribeLocalEvent<CMUMycotoxinInjectDoReanimateEvent>(OnReanimate);
        SubscribeLocalEvent<CMUPathogenWalkerComponent, MobStateChangedEvent>(OnWalkerDeath);
        SubscribeLocalEvent<CMUPathogenWalkerComponent, DamageChangedEvent>(OnWalkerDamageChanged);
        SubscribeLocalEvent<CMUPathogenWalkerComponent, ExaminedEvent>(OnWalkerExamined);
        SubscribeLocalEvent<CMUPathogenWalkerComponent, MindAddedMessage>(OnWalkerOccupied);
        SubscribeNetworkEvent<CMUPathogenWalkerAcceptNetEvent>(OnAcceptNet);
        SubscribeNetworkEvent<CMUPathogenWalkerDeclineNetEvent>(OnDeclineNet);
        SubscribeLocalEvent<BodyPartComponent, BodyPartSeveredEvent>(OnWalkerSevered);
    }

    private EntityUid? WalkerHive(EntityUid injector)
    {
        if (_hive.GetHive(injector) is { } hive)
            return hive.Owner;

        var hives = EntityQueryEnumerator<HiveComponent, MetaDataComponent>();
        while (hives.MoveNext(out var uid, out _, out var meta))
        {
            if (meta.EntityPrototype?.ID == "CMUPathogenHive")
                return uid;
        }

        return null;
    }

    private void OnCheckCapacity(ref CMUWalkerCapacityEvent args)
    {
        args.Full = IsFull(WalkerHive(args.Injector));
    }

    private bool IsFull(EntityUid? hive)
    {
        var remaining = _config.GetCVar(CMUWalkerCVars.MaxWalkersPerHive);
        if (remaining <= 0)
            return false;

        // Pending offers and scheduled revivals reserve a slot. Permanently dead bodies do not.
        var walkers = AllEntityQuery<CMUPathogenWalkerComponent, MobStateComponent>();
        while (walkers.MoveNext(out var uid, out var walker, out var mob))
        {
            if (walker.Hive != hive || TerminatingOrDeleted(uid) ||
                mob.CurrentState == MobState.Dead && walker.ReviveAt == null && walker.OfferExpiresAt == null)
                continue;

            if (--remaining == 0)
                return true;
        }

        return false;
    }

    private void OnReanimate(CMUMycotoxinInjectDoReanimateEvent ev)
    {
        var target = ev.Target;
        var injector = ev.Injector;

        if (HasComp<CMUPathogenWalkerComponent>(target) ||
            HasComp<CMUBloodburstedHostComponent>(target) ||
            HasComp<VictimBurstComponent>(target))
            return;

        if (HasComp<SynthComponent>(target) || HasComp<YautjaComponent>(target))
            return;

        var maxDeadTime = TryComp<CMUXenoMycotoxinInjectComponent>(injector, out var injectComp)
            ? injectComp.MaxCorpseDeadTime
            : DefaultMaxCorpseDeadTime;
        if (_walkerShared.IsCorpseTooDegraded(target, maxDeadTime))
            return;

        // Passive conversions reach this handler without the channel's validation.
        var hive = WalkerHive(injector);
        if (IsFull(hive))
            return;

        var walker = EnsureComp<CMUPathogenWalkerComponent>(target);
        walker.Hive = hive;
        if (hive is { } hiveUid)
            _hive.SetHive(target, hiveUid);

        RemComp<CMUOrganBlindnessComponent>(target);
        RemComp<CMUOrganVisionImpairmentComponent>(target);

        _faction.AddFaction(target, WalkerFaction);
        // the dogtag IFF came along otherwise and the walker's old side shot straight through it
        _hostileIFF.StripIFF(target);
        // Reanimatable hosts like monkeys can lack the language component entirely.
        EnsureComp<LanguageComponent>(target);
        _language.SetExclusiveLanguage(target, "Pathogen");

        EnsureComp<IntrinsicRadioReceiverComponent>(target);
        var transmitter = EnsureComp<IntrinsicRadioTransmitterComponent>(target);
        transmitter.Channels = [SharedChatSystem.HivemindChannel];
        var radio = EnsureComp<ActiveRadioComponent>(target);
        radio.Channels = [SharedChatSystem.HivemindChannel];
        EnsureComp<TacticalMapIconComponent>(target);

        EnsureComp<PullWhitelistComponent>(target);
        var whitelistEv = new SetPullWhitelistEvent(new EntityWhitelist
        {
            Components = new[] { "Xeno", "Infectable", "Synth", "Yautja" }
        });
        RaiseLocalEvent(target, ref whitelistEv);

        ApplyWalkerTraits(target, walker);
        EquipWalkerLoadout(target, walker);

        // If the victim has a connected player, show the offer popup.
        // Otherwise skip straight to ghost role.
        if (TryGetWalkerSession(target, out var session))
        {
            walker.OfferExpiresAt = _timing.CurTime + walker.OfferTimeout;
            walker.OfferResolved = false;
            Dirty(target, walker);

            RaiseNetworkEvent(new CMUPathogenWalkerOfferEvent(
                GetNetEntity(target),
                walker.OfferTimeout.TotalSeconds), session);
        }
        else
        {
            MakeGhostRole(target, walker);
        }

        Dirty(target, walker);
    }

    private void ApplyWalkerTraits(EntityUid target, CMUPathogenWalkerComponent walker)
    {
        _rmcStatus.GiveStunResistance(target, walker.StunResistance);
        RemComp<PainShockComponent>(target);
        RemComp<NoClothingSlowdownComponent>(target);
        RemComp<RMCStaminaComponent>(target);
        StripPain(target);

        var prying = EnsureComp<PryingComponent>(target);
        prying.PryPowered = true;
        prying.Force = false;
        prying.SpeedModifier = 0.45f;
        prying.PryingAlertProtoId = null;

        _movementSpeed.RefreshMovementSpeedModifiers(target);
    }

    private void EquipWalkerLoadout(EntityUid target, CMUPathogenWalkerComponent walker)
    {
        foreach (var slot in StrippedSlots)
        {
            if (_inventory.TryGetSlotEntity(target, slot, out var item) && item != null)
                _inventory.TryUnequip(target, slot, force: true);
        }

        EquipMarker(target, walker);
        EquipClaws(target, walker);
    }

    private void EquipClaws(EntityUid target, CMUPathogenWalkerComponent walker)
    {
        if (!TryComp<HandsComponent>(target, out var hands))
            return;

        var coords = Transform(target).Coordinates;
        foreach (var handId in hands.Hands.Keys)
        {
            var held = _hands.GetHeldItem((target, hands), handId);
            if (held is { } existing && HasComp<CMUPathogenWalkerClawsComponent>(existing))
                continue;

            if (held != null)
                _hands.TryDrop((target, hands), handId, checkActionBlocker: false, doDropInteraction: false);

            var claws = Spawn(walker.ClawsPrototype, coords);
            if (!_hands.TryPickup(target, claws, handId, checkActionBlocker: false, animate: false, handsComp: hands))
                QueueDel(claws);
        }
    }

    private void OnWalkerSevered(Entity<BodyPartComponent> part, ref BodyPartSeveredEvent args)
    {
        if (args.Type != BodyPartType.Head)
            return;

        if (!TryComp<CMUPathogenWalkerComponent>(args.Body, out var walker))
            return;

        // Decap is permanent death
        MakePermanentlyDead(args.Body, walker);
    }

    private void MakePermanentlyDead(EntityUid uid, CMUPathogenWalkerComponent walker)
    {
        walker.ReviveAt = null;
        walker.RevivesUsed = walker.MaxRevives;
        EndOffer(uid, walker);

        RemComp<GhostTakeoverAvailableComponent>(uid);
        RemComp<GhostRoleComponent>(uid);

        _popup.PopupEntity(Loc.GetString("cmu14-walker-permanent-death"), uid, PopupType.Medium);
    }

    private void OnWalkerOccupied(Entity<CMUPathogenWalkerComponent> ent, ref MindAddedMessage args)
    {
        // A new occupant must not inherit the previous player's timeout.
        if (ent.Comp.OfferExpiresAt != null)
            EndOffer(ent, ent.Comp);
    }

    private void EndOffer(EntityUid uid, CMUPathogenWalkerComponent walker)
    {
        walker.OfferResolved = true;
        walker.OfferExpiresAt = null;
        Dirty(uid, walker);
    }

    private void OnAcceptNet(CMUPathogenWalkerAcceptNetEvent ev, EntitySessionEventArgs args)
    {
        RespondToOffer(GetEntity(ev.Target), args.SenderSession, true);
    }

    private void OnDeclineNet(CMUPathogenWalkerDeclineNetEvent ev, EntitySessionEventArgs args)
    {
        RespondToOffer(GetEntity(ev.Target), args.SenderSession, false);
    }

    private void RespondToOffer(EntityUid uid, ICommonSession sender, bool accepted)
    {
        if (!TryComp<CMUPathogenWalkerComponent>(uid, out var walker) ||
            walker.OfferResolved || walker.OfferExpiresAt is not { } expiry || expiry <= _timing.CurTime ||
            !TryGetWalkerSession(uid, out var recipient) || recipient != sender)
            return;

        if (accepted)
        {
            EndOffer(uid, walker);
            Revive(uid, walker);
        }
        else
            MakeGhostRole(uid, walker);
    }

    private void MakeGhostRole(EntityUid uid, CMUPathogenWalkerComponent walker)
    {
        EndOffer(uid, walker);

        // Eject current mind so the ghost role system can hand out a fresh one.
        if (_mind.TryGetMind(uid, out var mindId, out _))
            _mind.TransferTo(mindId, null);

        var ghostRole = EnsureComp<GhostRoleComponent>(uid);
        ghostRole.RoleName = Loc.GetString("cmu14-walker-ghost-role-name");
        ghostRole.RoleDescription = Loc.GetString("cmu14-walker-ghost-role-desc");

        EnsureComp<GhostTakeoverAvailableComponent>(uid);

        Revive(uid, walker); // body is still alive/animated even before someone takes it
    }

    private void OnWalkerExamined(Entity<CMUPathogenWalkerComponent> walker, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        var locUser = ("user", Identity.Entity(walker, EntityManager));

        args.PushMarkup($"[color=red][bold]{Loc.GetString("cmu14-walker-examine-fungal-growth", locUser)}[/bold][/color]");

        if (walker.Comp.ReviveAt != null && _mobState.IsDead(walker))
            args.PushMarkup($"[color=orange][bold]{Loc.GetString("cmu14-walker-examine-reviving")}[/bold][/color]");
    }

    private void EquipMarker(EntityUid target, CMUPathogenWalkerComponent walker)
    {
        if (_inventory.TryGetSlotEntity(target, "head", out var existing) && existing != null)
        {
            if (HasComp<CMUPathogenWalkerMarkerComponent>(existing))
            {
                walker.MarkerItem = existing;
                return;
            }

            _inventory.TryUnequip(target, "head", force: true);
        }

        var marker = Spawn(walker.MarkerPrototype, Transform(target).Coordinates);
        if (_inventory.TryEquip(target, marker, "head", force: true))
            walker.MarkerItem = marker;
        else
            QueueDel(marker);
    }

    private void OnWalkerDeath(Entity<CMUPathogenWalkerComponent> walker, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead)
            return;

        if (walker.Comp.ReviveAt != null)
            return;

        if (TryComp<BodyComponent>(walker, out var body) && !_body.BodyHasPartType(walker, BodyPartType.Head, body))
        {
            MakePermanentlyDead(walker, walker.Comp);
            return;
        }

        if (ShouldPermanentlyDieFromTrauma(walker, walker.Comp))
        {
            MakePermanentlyDead(walker, walker.Comp);
            return;
        }

        if (walker.Comp.RevivesUsed >= walker.Comp.MaxRevives)
        {
            MakePermanentlyDead(walker, walker.Comp);
            return;
        }

        walker.Comp.RevivesUsed++;
        walker.Comp.ReviveAt = _timing.CurTime + walker.Comp.ReviveDelay;
        walker.Comp.PreReviveJitterPlayed = false;
        Dirty(walker);

        _popup.PopupEntity(Loc.GetString("cmu14-walker-death-reviving"), walker, PopupType.Medium);
    }

    private void OnWalkerDamageChanged(Entity<CMUPathogenWalkerComponent> walker, ref DamageChangedEvent args)
    {
        if (walker.Comp.ReviveAt == null || !_mobState.IsDead(walker))
            return;

        if (ShouldPermanentlyDieFromTrauma(walker, walker.Comp))
            MakePermanentlyDead(walker, walker.Comp);
    }

    private bool ShouldPermanentlyDieFromTrauma(EntityUid uid, CMUPathogenWalkerComponent walker)
    {
        if (_flammable.IsOnFire(uid))
            return true;

        if (walker.PermanentDeathDamageThreshold > 0f &&
            TryComp<DamageableComponent>(uid, out var damageable) &&
            _damageable.GetTotalDamage((uid, damageable)) >= FixedPoint2.New(walker.PermanentDeathDamageThreshold))
        {
            return true;
        }

        return false;
    }

    public override void Update(float frameTime)
    {
        if (_net.IsClient)
            return;

        var time = _timing.CurTime;
        var jitterWarning = TimeSpan.FromSeconds(5);

        var query = EntityQueryEnumerator<CMUPathogenWalkerComponent, MobStateComponent>();
        while (query.MoveNext(out var uid, out var walker, out var mobState))
        {
            // Offer timeout — independent of revive logic
            if (!walker.OfferResolved &&
                walker.OfferExpiresAt != null &&
                time >= walker.OfferExpiresAt)
            {
                MakeGhostRole(uid, walker);
            }

            if (walker.ReviveAt == null)
                continue;

            if (mobState.CurrentState == MobState.Dead && ShouldPermanentlyDieFromTrauma(uid, walker))
            {
                MakePermanentlyDead(uid, walker);
                continue;
            }

            if (!walker.PreReviveJitterPlayed &&
                mobState.CurrentState == MobState.Dead &&
                time >= walker.ReviveAt - jitterWarning)
            {
                walker.PreReviveJitterPlayed = true;
                Dirty(uid, walker);
                _jitter.DoJitter(uid, jitterWarning, true, 14f, 5f, true);

                if (TryGetWalkerSession(uid, out var warnSession))
                {
                    RaiseNetworkEvent(new CMUPathogenWalkerReviveWarningEvent(
                        GetNetEntity(uid), jitterWarning.TotalSeconds), warnSession);
                }
            }

            if (time < walker.ReviveAt)
                continue;

            walker.ReviveAt = null;
            Dirty(uid, walker);

            if (mobState.CurrentState != MobState.Dead)
                continue;

            if (TryComp<BodyComponent>(uid, out var body) && !_body.BodyHasPartType(uid, BodyPartType.Head, body))
            {
                MakePermanentlyDead(uid, walker);
                continue;
            }

            if (TryGetWalkerSession(uid, out _))
                Revive(uid, walker);
            else
                MakeGhostRole(uid, walker); // nobody home — hand it off as a ghost role instead
        }

        if (time >= _nextPheromoneSync)
        {
            _nextPheromoneSync = time + PheromoneSyncInterval;
            UpdateWalkerPheromones();
        }
    }

    private void UpdateWalkerPheromones()
    {
        var emitters = new List<(EntityUid Uid, XenoPheromones Type, float Range, float Multiplier)>();
        var emitterQuery = EntityQueryEnumerator<XenoActivePheromonesComponent, XenoPheromonesComponent>();
        while (emitterQuery.MoveNext(out var emitterUid, out _, out _))
        {
            if (TerminatingOrDeleted(emitterUid) || _mobState.IsDead(emitterUid))
                continue;

            if (_pheromones.TryGetActivePheromoneInfo(emitterUid, out var type, out var range, out var mult) &&
                range > 0f &&
                mult > 0f)
            {
                emitters.Add((emitterUid, type, range, mult));
            }
        }

        var walkerQuery = EntityQueryEnumerator<CMUPathogenWalkerComponent, MobStateComponent>();
        while (walkerQuery.MoveNext(out var uid, out var walker, out var mobState))
        {
            float frenzy = 0f;
            float warding = 0f;
            float recovery = 0f;

            if (mobState.CurrentState != MobState.Dead && walker.PheromoneEffectScale > 0f)
            {
                foreach (var (emitterUid, type, range, mult) in emitters)
                {
                    if (!_hive.FromSameHiveOrAlly(emitterUid, uid))
                        continue;

                    if (!_transform.InRange(emitterUid, uid, range))
                        continue;

                    var scaled = mult * walker.PheromoneEffectScale;
                    switch (type)
                    {
                        case XenoPheromones.Frenzy:
                            frenzy = MathF.Max(frenzy, scaled);
                            break;
                        case XenoPheromones.Warding:
                            warding = MathF.Max(warding, scaled);
                            break;
                        case XenoPheromones.Recovery:
                            recovery = MathF.Max(recovery, scaled);
                            break;
                    }
                }
            }

            var frenzyChanged = MathF.Abs(walker.FrenzyMultiplier - frenzy) > 0.001f;
            var anyChanged = frenzyChanged ||
                             MathF.Abs(walker.WardingMultiplier - warding) > 0.001f ||
                             MathF.Abs(walker.RecoveryMultiplier - recovery) > 0.001f;

            if (anyChanged)
            {
                walker.FrenzyMultiplier = frenzy;
                walker.WardingMultiplier = warding;
                walker.RecoveryMultiplier = recovery;
                Dirty(uid, walker);
            }

            if (frenzyChanged)
                _movementSpeed.RefreshMovementSpeedModifiers(uid);

            if (recovery > 0f &&
                mobState.CurrentState == MobState.Alive &&
                !_flammable.IsOnFire(uid) &&
                TryComp<DamageableComponent>(uid, out var damageable) &&
                _damageable.GetTotalDamage((uid, damageable)) > FixedPoint2.Zero)
            {
                var heal = -_rmcDamageable.DistributeTypesTotal((uid, damageable), FixedPoint2.New(recovery * RecoveryHealPerMultPerSecond));
                _damageable.TryChangeDamage(uid, heal);
            }
        }
    }

    private void StripPain(EntityUid uid)
    {
        foreach (var effect in PainStatusEffects)
            _status.TryRemoveStatusEffect(uid, effect);
    }

    private void Revive(EntityUid uid, CMUPathogenWalkerComponent walker)
    {
        // Full CMU heal: parts, organs, bones, wounds, status effects - not just DamageableComponent.
        RaiseLocalEvent(uid, new RejuvenateEvent());

        if (walker.Hive is { } hiveUid && !TerminatingOrDeleted(hiveUid))
            _hive.SetHive(uid, hiveUid);

        _mobState.ChangeMobState(uid, MobState.Alive, null);

        _humanoidAppearance.TrySetColors(uid, walker.WalkerSkinColor, walker.WalkerEyeColor);

        ApplyWalkerTraits(uid, walker);
        EquipWalkerLoadout(uid, walker);

        _popup.PopupEntity(Loc.GetString("cmu14-walker-rise"), uid, PopupType.LargeCaution);
    }

    private bool TryGetWalkerSession(EntityUid uid, out ICommonSession session)
    {
        session = default!;
        if (_mind.TryGetMind(uid, out _, out var mind) &&
            mind.UserId != null &&
            _player.TryGetSessionById(mind.UserId.Value, out var found))
        {
            session = found;
            return true;
        }

        return false;
    }
}
