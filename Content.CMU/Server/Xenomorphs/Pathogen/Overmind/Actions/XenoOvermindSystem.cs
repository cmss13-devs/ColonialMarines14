using Content.Shared.CMU14.Xenomorphs.Pathogen.Archon;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Overmind;
using Content.Shared._RMC14.Dialog;
using Content.Shared._RMC14.Xenonids.Evolution;
using Content.Shared._RMC14.Xenonids.Maturing;
using Content.Shared._RMC14.Xenonids.Name;
using Content.Shared._RMC14.Xenonids.Plasma;
using Content.Shared.FixedPoint;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Eye;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Dynamics;
using Robust.Shared.Physics.Systems;
using Content.Shared.Tag;
using Robust.Shared.Prototypes;
using Content.Shared.Actions;
using Robust.Shared.Network;
using Robust.Shared.Timing;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.Egg;
using Content.Shared._RMC14.Xenonids.Eye;
using Content.Shared._RMC14.Xenonids.Watch;
using Content.Shared.Popups;
using Content.Shared._RMC14.Xenonids;
using Content.Server._RMC14.Announce;
using Content.Server.GameTicking;
using Content.Shared._RMC14.Actions;
using Robust.Shared.Player;

namespace Content.Server.CMU14.Xenomorphs.Pathogen.Overmind;

public sealed partial class CMUXenoOvermindSystem : EntitySystem
{
    [Dependency] private CMUXenoOvermindAppearanceSystem _appearance = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private DialogSystem _dialog = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private XenoEvolutionSystem _evolution = default!;
    [Dependency] private XenoMaturingSystem _maturing = default!;
    [Dependency] private FixtureSystem _fixtures = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedEyeSystem _eye = default!;
    [Dependency] private TagSystem _tag = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedMoverController _mover = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedXenoHiveSystem _hive = default!;
    [Dependency] private SharedXenoNameSystem _xenoName = default!;
    [Dependency] private SharedXenoWatchSystem _xenoWatch = default!;
    [Dependency] private QueenEyeSystem _queenEye = default!;
    [Dependency] private XenoAnnounceSystem _xenoAnnounce = default!;
    [Dependency] private SharedRMCActionsSystem _rmcActions = default!;
    [Dependency] private GameTicker _gameTicker = default!;
    [Dependency] private XenoPlasmaSystem _plasma = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;

    private static readonly ProtoId<TagPrototype> DoorBumpOpenerTag = "DoorBumpOpener";
    private static readonly EntProtoId EyeProto = "CMU14XenoOvermindEye";
    private static readonly EntProtoId ArchonPrototype = "CMU14XenoArchon";
    private static readonly EntProtoId FallbackReturnCaste = "CMU14XenoNeomorph";

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUXenoOvermindComponent, ComponentStartup>(OnOvermindInit);
        SubscribeLocalEvent<CMUXenoOvermindComponent, CMUXenoOvermindChangeFormActionEvent>(OnChangeForm);
        SubscribeLocalEvent<CMUXenoOvermindComponent, CMUXenoOvermindExitActionEvent>(OnExitOvermindAction);
        SubscribeLocalEvent<CMUXenoOvermindComponent, CMUXenoOvermindExitConfirmEvent>(OnExitOvermindConfirm);
        SubscribeLocalEvent<CMUXenoOvermindComponent, CMUXenoOvermindExitDoAfterEvent>(OnExitOvermindDoAfter);
        SubscribeLocalEvent<CMUXenoOvermindComponent, CMUXenoOvermindFormChangedEvent>(OnFormChanged);
        SubscribeLocalEvent<CMUXenoOvermindComponent, ComponentShutdown>(OnOvermindShutdown);
        SubscribeLocalEvent<CMUXenoOvermindComponent, GetVisMaskEvent>(OnGetVisMask);
        SubscribeLocalEvent<CMUXenoOvermindComponent, XenoUnwatchEvent>(OnUnwatch);
        SubscribeLocalEvent<CMUXenoOvermindComponent, XenoWatchEvent>(OnWatch);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_net.IsClient)
            return;

        var now = _timing.CurTime;
        var roundDuration = _gameTicker.RoundDuration();
        var query = EntityQueryEnumerator<CMUXenoOvermindComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (_mobState.IsDead(uid))
                continue;

            if (!comp.PhysicalFormAnnounced && roundDuration >= comp.PhysicalFormUnlockAt)
            {
                comp.PhysicalFormAnnounced = true;
                Dirty(uid, comp);
                if (TryComp<CMUXenoOvermindAppearanceComponent>(uid, out var physAppearance) && physAppearance.Incorporeal)
                    _popup.PopupEntity(Loc.GetString("cmu14-overmind-physical-unlocked"), uid, uid, PopupType.LargeCaution);
            }

            if (now >= comp.NextPlasmaTickAt &&
                TryComp<CMUXenoOvermindAppearanceComponent>(uid, out var formApp) &&
                TryComp<XenoPlasmaComponent>(uid, out var plasma))
            {
                comp.NextPlasmaTickAt = now + TimeSpan.FromSeconds(1);

                if (formApp.Incorporeal)
                {
                    if (comp.EyeBonusPlasmaPerSecond > 0f)
                        _plasma.RegenPlasma((uid, plasma), comp.EyeBonusPlasmaPerSecond);
                }
                else if (!formApp.InTransition && comp.PhysicalPlasmaDrainPerSecond > 0f)
                {
                    var drain = FixedPoint2.Min(plasma.Plasma, comp.PhysicalPlasmaDrainPerSecond);
                    if (drain > FixedPoint2.Zero)
                        _plasma.TryRemovePlasma((uid, plasma), drain);

                    if (plasma.Plasma <= FixedPoint2.Zero)
                    {
                        if (comp.LinkedCore is { } linkedCore && !TerminatingOrDeleted(linkedCore))
                            _transform.SetCoordinates(uid, Transform(linkedCore).Coordinates);

                        _popup.PopupEntity(
                            Loc.GetString("cmu14-overmind-physical-collapsed"),
                            uid,
                            uid,
                            PopupType.LargeCaution);
                        _appearance.ForceIncorporeal((uid, formApp));
                    }
                    else if (!comp.LowPlasmaWarned && plasma.Plasma <= comp.PhysicalLowPlasmaWarning)
                    {
                        comp.LowPlasmaWarned = true;
                        _popup.PopupEntity(
                            Loc.GetString("cmu14-overmind-physical-low-plasma"),
                            uid,
                            uid,
                            PopupType.MediumCaution);
                    }
                }
            }

            if (comp.Strengthened || comp.StrengthenAt is not { } strengthenAt || now < strengthenAt)
                continue;

            if (comp.LinkedCore is not { } coreUid || TerminatingOrDeleted(coreUid))
                continue;

            comp.Strengthened = true;
            Dirty(uid, comp);
            _appearance.OnStrengthened(uid);
            if (TryComp<CMUXenoOvermindAppearanceComponent>(uid, out var appearance) && !appearance.Incorporeal)
            {
                GrantFormActions(uid, comp.StrengthenedPhysicalFormActions, comp.PhysicalFormActionEntities);
                Dirty(uid, comp);
            }
            _popup.PopupEntity(Loc.GetString("cmu14-overmind-strengthened"), uid, uid, PopupType.LargeCaution);
        }
    }

    private void OnExitOvermindAction(Entity<CMUXenoOvermindComponent> ent, ref CMUXenoOvermindExitActionEvent args)
    {
        if (args.Handled || _mobState.IsDead(ent))
            return;

        args.Handled = true;
        _dialog.OpenConfirmation(
            ent.Owner,
            Loc.GetString("cmu14-overmind-exit-title"),
            Loc.GetString("cmu14-overmind-exit-confirm"),
            new CMUXenoOvermindExitConfirmEvent());
    }

    private void OnExitOvermindConfirm(Entity<CMUXenoOvermindComponent> ent, ref CMUXenoOvermindExitConfirmEvent args)
    {
        if (_net.IsClient || _mobState.IsDead(ent))
            return;

        var doAfter = new DoAfterArgs(
            EntityManager,
            ent.Owner,
            ent.Comp.ExitOvermindDuration,
            new CMUXenoOvermindExitDoAfterEvent(),
            ent.Owner)
        {
            BreakOnMove = true,
            BreakOnDamage = false,
            BlockDuplicate = true,
            NeedHand = false,
        };

        if (_doAfter.TryStartDoAfter(doAfter))
        {
            _popup.PopupEntity(
                Loc.GetString("cmu14-overmind-exit-start"),
                ent.Owner,
                ent.Owner,
                PopupType.MediumCaution);
        }
    }

    private void OnExitOvermindDoAfter(Entity<CMUXenoOvermindComponent> ent, ref CMUXenoOvermindExitDoAfterEvent args)
    {
        if (_net.IsClient || args.Handled)
            return;

        args.Handled = true;

        if (args.Cancelled || _mobState.IsDead(ent))
        {
            if (!TerminatingOrDeleted(ent))
            {
                _popup.PopupEntity(
                    Loc.GetString("cmu14-overmind-exit-cancelled"),
                    ent.Owner,
                    ent.Owner,
                    PopupType.SmallCaution);
            }

            return;
        }

        EjectOvermind(ent, announceExit: true);
    }

    /// <summary>
    /// Ejects the Overmind back into its previous caste (matching CMSS13 PR #13560 unset_overmind),
    /// used both when stepping down voluntarily and when the last Blight Core is destroyed.
    /// </summary>
    public EntityUid? EjectOvermind(Entity<CMUXenoOvermindComponent> ent, bool announceExit = true)
    {
        if (_net.IsClient || TerminatingOrDeleted(ent) || _mobState.IsDead(ent))
            return null;

        if (ent.Comp.LinkedCore is { } coreUid && TryComp(coreUid, out CMUBlightCoreComponent? core))
        {
            if (core.CurrentOvermind == GetNetEntity(ent.Owner))
            {
                core.CurrentOvermind = null;
                Dirty(coreUid, core);
            }
        }

        ent.Comp.LinkedCore = null;
        Dirty(ent);

        var hive = _hive.GetHive(ent.Owner);
        if (hive is { } h)
        {
            if (TryComp(ent.Owner, out ActorComponent? actor))
            {
                var state = EnsureComp<CMUPathogenHiveStateComponent>(h.Owner);
                state.LastOvermindUserId = actor.PlayerSession.UserId;
                Dirty(h.Owner, state);
            }

            if (announceExit)
                PopupToHive(h, Loc.GetString("cmu14-overmind-exit-announced", ("name", Name(ent.Owner))), ent.Owner);
        }

        var returnCaste = ent.Comp.PreviousCaste ?? ArchonPrototype;
        if (returnCaste == ArchonPrototype && _evolution.HasLiving<CMUXenoArchonComponent>(1, hive: hive?.Owner))
            returnCaste = FallbackReturnCaste;

        var wasArchonMature = ent.Comp.WasArchonMature;
        var returnedUid = _evolution.EvolveTo(ent.Owner, returnCaste);
        _xenoName.TransferXenoName(ent.Owner, returnedUid);
        if (wasArchonMature &&
            TryComp(returnedUid, out XenoMaturingComponent? maturing))
        {
            _maturing.Mature((returnedUid, maturing));
        }

        return returnedUid;
    }

    private void OnGetVisMask(Entity<CMUXenoOvermindComponent> ent, ref GetVisMaskEvent args)
    {
        if (ent.Comp.Eye != null)
            args.VisibilityMask |= (int) VisibilityFlags.Xeno;
    }

    private void OnOvermindInit(Entity<CMUXenoOvermindComponent> ent, ref ComponentStartup args)
    {
        EnterEyeForm(ent);
        EnsureComp<XenoAttachedOvipositorComponent>(ent.Owner);

        Timer.Spawn(0, () =>
        {
            if (TerminatingOrDeleted(ent))
                return;

            GrantFormActions(ent.Owner, ent.Comp.EyeFormActions, ent.Comp.EyeFormActionEntities);
            Dirty(ent);
            EnsurePathogenHive(ent.Owner);

            if (_net.IsClient)
                return;

            var hasCoreNow = false;
            var overmindHive = _hive.GetHive(ent.Owner);
            var coreQuery = EntityQueryEnumerator<CMUBlightCoreComponent, HiveMemberComponent>();
            while (coreQuery.MoveNext(out _, out _, out var member))
            {
                if (overmindHive is { } h && member.Hive == h.Owner)
                {
                    hasCoreNow = true;
                    break;
                }
            }

            if (!hasCoreNow)
            {
                if (overmindHive is { } hive)
                    PopupToHive(hive, Loc.GetString("cmu14-overmind-no-core-initial"), ent.Owner);

                var deadline = _timing.CurTime + TimeSpan.FromMinutes(5);
                Timer.Spawn(TimeSpan.FromSeconds(5), () => CheckBlightCoreWarnings(ent.Owner, deadline));
            }
        });
    }

    private void PopupToHive(Entity<HiveComponent> hive, string message, EntityUid? source = null)
    {
        _xenoAnnounce.AnnounceToHive(source ?? EntityUid.Invalid, hive.Owner, message, hive.Comp.AnnounceSound, PopupType.LargeCaution);
    }

    private void OnOvermindShutdown(Entity<CMUXenoOvermindComponent> ent, ref ComponentShutdown args)
    {
        RemoveEye(ent);
        RevokeFormActions(ent.Owner, ent.Comp.EyeFormActionEntities);
        RevokeFormActions(ent.Owner, ent.Comp.PhysicalFormActionEntities);
    }

    private void OnFormChanged(Entity<CMUXenoOvermindComponent> ent, ref CMUXenoOvermindFormChangedEvent args)
    {
        if (args.Incorporeal)
        {
            if (ent.Comp.HasManifestedOnce && ent.Comp.PhysicalFormCooldown > TimeSpan.Zero)
                ent.Comp.NextPhysicalFormAt = _timing.CurTime + ent.Comp.PhysicalFormCooldown;

            ent.Comp.LowPlasmaWarned = false;
            ent.Comp.NextPlasmaTickAt = _timing.CurTime + TimeSpan.FromSeconds(1);

            EnterEyeForm(ent);

            // Swap actions: remove physical, grant eye
            RevokeFormActions(ent.Owner, ent.Comp.PhysicalFormActionEntities);
            GrantFormActions(ent.Owner, ent.Comp.EyeFormActions, ent.Comp.EyeFormActionEntities);

            // Grant unlimited construction range (same mechanism the Queen gets from an attached ovipositor)
            EnsureComp<XenoAttachedOvipositorComponent>(ent.Owner);

            // Fire ovipositor-equivalent event so construction range unlocks hive-wide
            var oviEv = new XenoOvipositorChangedEvent(true, ent.Owner, _hive.GetHive(ent.Owner)?.Owner);
            RaiseLocalEvent(ent.Owner, ref oviEv, true);
        }
        else
        {
            ent.Comp.HasManifestedOnce = true;
            ent.Comp.LowPlasmaWarned = false;
            ent.Comp.NextPlasmaTickAt = _timing.CurTime + TimeSpan.FromSeconds(1);

            EnterPhysicalForm(ent);

            _popup.PopupEntity(
                Loc.GetString("cmu14-overmind-physical-entered"),
                ent.Owner,
                ent.Owner,
                PopupType.MediumCaution);

            // Swap actions: remove eye, grant physical (plus strengthened physical actions if unlocked)
            RevokeFormActions(ent.Owner, ent.Comp.EyeFormActionEntities);
            GrantFormActions(ent.Owner, ent.Comp.PhysicalFormActions, ent.Comp.PhysicalFormActionEntities);
            if (ent.Comp.Strengthened)
                GrantFormActions(ent.Owner, ent.Comp.StrengthenedPhysicalFormActions, ent.Comp.PhysicalFormActionEntities);

            // Revoke unlimited construction range
            RemCompDeferred<XenoAttachedOvipositorComponent>(ent.Owner);

            // Revoke construction range unlock
            var oviEv = new XenoOvipositorChangedEvent(false, ent.Owner, _hive.GetHive(ent.Owner)?.Owner);
            RaiseLocalEvent(ent.Owner, ref oviEv, true);
        }

        Dirty(ent);
    }

    private void GrantFormActions(EntityUid uid, List<EntProtoId> actionIds, Dictionary<EntProtoId, EntityUid> tracker)
    {
        foreach (var actionId in actionIds)
        {
            if (tracker.ContainsKey(actionId))
                continue;

            if (_actions.AddAction(uid, actionId) is not { } spawned)
                continue;

            tracker[actionId] = spawned;

            // the action entity is respawned on every form swap, so put back whatever cooldown it left with
            if (TryComp(uid, out CMUXenoOvermindComponent? overmind) &&
                overmind.FormActionCooldowns.Remove(actionId, out var cooldown) &&
                cooldown.End > _timing.CurTime)
            {
                _actions.SetCooldown(spawned, cooldown.Start, cooldown.End);
            }
        }
    }

    private void RevokeFormActions(EntityUid uid, Dictionary<EntProtoId, EntityUid> tracker)
    {
        TryComp(uid, out CMUXenoOvermindComponent? overmind);
        foreach (var (actionId, actionEntity) in tracker)
        {
            if (overmind != null &&
                _actions.GetAction(actionEntity, false) is { Comp.Cooldown: { } cooldown } &&
                cooldown.End > _timing.CurTime)
            {
                overmind.FormActionCooldowns[actionId] = cooldown;
            }

            _actions.RemoveAction(uid, actionEntity);
        }
        tracker.Clear();
    }

    private void EnsurePathogenHive(EntityUid uid)
    {
        if (TerminatingOrDeleted(uid))
            return;

        if (_hive.GetHive(uid) != null)
            return;

        var hives = EntityQueryEnumerator<HiveComponent, MetaDataComponent>();
        while (hives.MoveNext(out var hiveUid, out _, out var meta))
        {
            if (meta.EntityPrototype?.ID != "CMUPathogenHive")
                continue;

            Log.Debug($"EnsurePathogenHive: assigning Overmind {ToPrettyString(uid)} to {ToPrettyString(hiveUid)}");
            _hive.SetHive(uid, hiveUid);

            // Fire ovipositor-equivalent event now that the hive is actually known, so hive-wide
            // construction-range unlock listeners get a valid hive rather than null.
            var oviEv = new XenoOvipositorChangedEvent(true, uid, hiveUid);
            RaiseLocalEvent(uid, ref oviEv, true);
            return;
        }

        // a 0 ms timer re-ran every tick for as long as no pathogen hive existed (admin spawns, rounds without one)
        // and spun test threads forever. keep retrying, just slowly
        Log.Debug($"EnsurePathogenHive: CMUPathogenHive not found for {ToPrettyString(uid)}, retrying");
        Timer.Spawn(TimeSpan.FromSeconds(1), () => EnsurePathogenHive(uid));
    }

    private void OnChangeForm(Entity<CMUXenoOvermindComponent> ent, ref CMUXenoOvermindChangeFormActionEvent args)
    {
        if (args.Handled)
            return;

        if (!TryComp(ent, out CMUXenoOvermindAppearanceComponent? appearance))
            return;

        if (appearance.Incorporeal)
        {
            var remaining = ent.Comp.PhysicalFormUnlockAt - _gameTicker.RoundDuration();
            if (remaining > TimeSpan.Zero)
            {
                var minutes = (int) remaining.TotalMinutes;
                var seconds = remaining.Seconds;
                _popup.PopupEntity(
                    Loc.GetString("cmu14-overmind-physical-locked", ("minutes", minutes), ("seconds", seconds)),
                    ent.Owner,
                    ent.Owner,
                    PopupType.SmallCaution);
                return;
            }

            if (_timing.CurTime < ent.Comp.NextPhysicalFormAt)
            {
                var cdSeconds = Math.Max(1, (int) Math.Ceiling((ent.Comp.NextPhysicalFormAt - _timing.CurTime).TotalSeconds));
                _popup.PopupEntity(
                    Loc.GetString("cmu14-overmind-physical-cooldown", ("seconds", cdSeconds)),
                    ent.Owner,
                    ent.Owner,
                    PopupType.SmallCaution);
                return;
            }

            if (ent.Comp.PhysicalFormMinPlasma > 0f &&
                TryComp<XenoPlasmaComponent>(ent.Owner, out var plasma) &&
                plasma.Plasma < ent.Comp.PhysicalFormMinPlasma)
            {
                _popup.PopupEntity(
                    Loc.GetString("cmu14-overmind-physical-need-plasma", ("plasma", (int) ent.Comp.PhysicalFormMinPlasma)),
                    ent.Owner,
                    ent.Owner,
                    PopupType.SmallCaution);
                return;
            }

            if (TryComp(ent, out DamageableComponent? dmg) &&
                _damageable.GetTotalDamage((ent.Owner, dmg)) > 0)
            {
                _popup.PopupEntity(Loc.GetString("cmu14-overmind-wounded-form"), ent.Owner, ent.Owner);
                return;
            }
        }

        if (!_appearance.TryBeginFormChange((ent.Owner, appearance)))
            return;

        args.Handled = true;
    }

    private void EnterEyeForm(Entity<CMUXenoOvermindComponent> ent)
    {
        SetIncorporealPhysics(ent.Owner, true);
        SetActionOrder(ent, ent.Comp.EyeFormActionOrderId);

        if (_net.IsClient)
            return;

        var eye = SpawnAtPosition(EyeProto, Transform(ent.Owner).Coordinates);
        ent.Comp.Eye = eye;
        Dirty(ent);

        // So the shared watch system's move-input handler (which fires on the relay
        // target, i.e. this eye entity) can resolve the controlling player's
        // ActorComponent via the body and auto-unwatch on movement.
        _queenEye.SetQueen(eye, ent.Owner);

        var eyeComp = EnsureComp<EyeComponent>(ent.Owner);
        _eye.SetDrawFov(ent.Owner, false, eyeComp);
        _eye.SetDrawLight(ent.Owner, false);
        _eye.SetPvsScale(ent.Owner, 1.5f);
        _eye.SetTarget(ent.Owner, eye, eyeComp);
        _eye.RefreshVisibilityMask(ent.Owner);
        _mover.SetRelay(ent.Owner, eye);
    }

    private void EnterPhysicalForm(Entity<CMUXenoOvermindComponent> ent)
    {
        RemoveEye(ent);
        SetIncorporealPhysics(ent.Owner, false);
        SetActionOrder(ent, ent.Comp.PhysicalFormActionOrderId);

        if (TryComp(ent.Owner, out EyeComponent? eyeComp))
        {
            _eye.SetDrawFov(ent.Owner, true, eyeComp);
            _eye.SetDrawLight(ent.Owner, true);
            _eye.SetPvsScale(ent.Owner, 1f);
            _eye.SetTarget(ent.Owner, null, eyeComp);
            _eye.RefreshVisibilityMask(ent.Owner);
        }

        RemComp<RelayInputMoverComponent>(ent.Owner);
    }

    private void SetActionOrder(Entity<CMUXenoOvermindComponent> ent, EntProtoId id)
    {
        _rmcActions.SetOrderId(ent.Owner, id);
    }

    private void OnWatch(Entity<CMUXenoOvermindComponent> ent, ref XenoWatchEvent args)
    {
        // Mirror XenoWatchingComponent onto the Overmind's own spawned eye entity, same as
        // QueenEyeSystem.OnQueenEyeActionWatch does for a normal Queen's spawned Queen Eye.
        // MoveInputEvent fires on the relay target (the eye), not the body, so XenoWatchingComponent
        // must live there for OnXenoMoveInput to catch movement and auto-unwatch.
        if (ent.Comp.Eye is not { } eye)
            return;

        _xenoWatch.SetWatching(eye, args.Watching);
    }

    private void OnUnwatch(Entity<CMUXenoOvermindComponent> ent, ref XenoUnwatchEvent args)
    {
        if (ent.Comp.Eye is not { } eye)
            return;

        _xenoWatch.ClearEyeWatch(eye);

        if (TryComp(ent.Owner, out EyeComponent? eyeComp))
            _eye.SetTarget(ent.Owner, eye, eyeComp);
    }

    private void RemoveEye(Entity<CMUXenoOvermindComponent> ent)
    {
        if (ent.Comp.Eye is not { } eye)
            return;

        if (_net.IsServer)
            QueueDel(eye);

        ent.Comp.Eye = null;
        Dirty(ent);
    }

    private void SetIncorporealPhysics(EntityUid uid, bool incorporeal)
    {
        if (!TryComp(uid, out PhysicsComponent? physics) ||
            !TryComp(uid, out FixturesComponent? fixtures))
            return;

        var hard = !incorporeal;
        var toRebuild = new List<(string Id, Fixture Fixture)>(fixtures.Fixtures.Count);

        foreach (var (id, fixture) in fixtures.Fixtures)
            toRebuild.Add((id, fixture));

        foreach (var (id, fixture) in toRebuild)
        {
            if (fixture.Hard == hard)
                continue;

            var shape = fixture.Shape;
            var density = fixture.Density;
            var layer = fixture.CollisionLayer;
            var mask = fixture.CollisionMask;
            var friction = fixture.Friction;
            var restitution = fixture.Restitution;

            _fixtures.DestroyFixture(uid, id, fixture, updates: false, body: physics, manager: fixtures);
            _fixtures.TryCreateFixture(uid, shape, id, density, hard, layer, mask, friction, restitution,
                updates: false, manager: fixtures, body: physics);
        }

        _fixtures.FixtureUpdate(uid, manager: fixtures, body: physics);
        _physics.SetCanCollide(uid, !incorporeal, body: physics);

        if (incorporeal)
            _tag.RemoveTag(uid, DoorBumpOpenerTag);
        else
            _tag.AddTag(uid, DoorBumpOpenerTag);
    }

    private void CheckBlightCoreWarnings(EntityUid overmind, TimeSpan deadline)
    {
        if (_net.IsClient)
            return;

        if (TerminatingOrDeleted(overmind))
            return;

        if (_mobState.IsDead(overmind))
            return;

        // If a blight core now exists in the hive, cancel warnings
        var coreQuery = EntityQueryEnumerator<CMUBlightCoreComponent, HiveMemberComponent>();
        while (coreQuery.MoveNext(out _, out _, out var member))
        {
            if (_hive.GetHive(overmind) is { } oHive && member.Hive == oHive.Owner)
                return; // core exists, no need to warn or kill
        }

        var remaining = deadline - _timing.CurTime;

        if (remaining <= TimeSpan.Zero)
        {
            // Time's up — eject Overmind back into its previous caste instead of deleting the player
            if (_hive.GetHive(overmind) is { } hive)
                PopupToHive(hive, Loc.GetString("cmu14-overmind-no-core-died"), overmind);

            if (TryComp(overmind, out CMUXenoOvermindComponent? overmindComp))
                EjectOvermind((overmind, overmindComp), announceExit: false);
            else
                QueueDel(overmind);
            return;
        }

        // Announce at 2 min and 1 min remaining
        if (remaining <= TimeSpan.FromMinutes(2) && remaining > TimeSpan.FromMinutes(2) - TimeSpan.FromSeconds(5))
        {
            if (_hive.GetHive(overmind) is { } hive)
                PopupToHive(hive, Loc.GetString("cmu14-overmind-no-core-warning-2min"), overmind);
        }
        else if (remaining <= TimeSpan.FromMinutes(1) && remaining > TimeSpan.FromMinutes(1) - TimeSpan.FromSeconds(5))
        {
            if (_hive.GetHive(overmind) is { } hive)
                PopupToHive(hive, Loc.GetString("cmu14-overmind-no-core-warning-1min"), overmind);
        }

        Timer.Spawn(TimeSpan.FromSeconds(5), () => CheckBlightCoreWarnings(overmind, deadline));
    }
}
