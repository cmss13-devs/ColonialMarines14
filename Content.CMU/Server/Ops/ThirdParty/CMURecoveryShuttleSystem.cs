using System.Numerics;
using Content.Server._RMC14.Dropship;
using Content.Server.Administration.Logs;
using Content.Server.Chat.Managers;
using Content.Server.CMU14.Fob;
using Content.Server.GameTicking;
using Content.Server.Shuttles.Events;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Marines.Squads;
using Content.Shared._RMC14.Rules;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.CMU14.Dropship.TacticalLand;
using Content.Shared.CMU14.Ops;
using Content.Shared.CMU14.Round;
using Content.Shared.CMU14.Threats;
using Content.Shared.Database;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.GameTicking;
using Content.Shared.Ghost.Components;
using Content.Shared.Interaction;
using Content.Shared.Mind;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Roles.Jobs;
using Content.Shared.Shuttles.Components;
using Content.Shared.UserInterface;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Ops.ThirdParty;

public enum RecoveryPhase : byte { Inbound, Boarding, Returning, Complete }

[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class CMURecoveryShuttleComponent : Component
{
    public EntityUid Caller;
    public EntityUid LandingZone;
    public EntityUid ReturnPad;
    public EntityUid Console;
    public EntityUid Seat;
    public RecoveryPhase Phase;
    public bool Boarded;
    public EntityUid? Squad;
    public TimeSpan? StrikeTeamBoardingTime;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan Departure;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan RetryAt;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextWarning;
}

[RegisterComponent]
public sealed partial class CMURecoveryHatchComponent : Component;

/// <summary>On the mind of a passenger who left alive, even after their body has been removed.</summary>
[RegisterComponent]
public sealed partial class CMUExtractedAliveComponent : Component;

public sealed partial class CMURecoveryShuttleSystem : EntitySystem
{
    [Dependency] private IAdminLogManager _adminLogs = default!;
    [Dependency] private SharedBuckleSystem _buckle = default!;
    [Dependency] private IChatManager _chat = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private DropshipSystem _dropship = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedJobSystem _jobs = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedMindSystem _minds = default!;
    [Dependency] private MobStateSystem _mob = default!;
    [Dependency] private ThirdPartySystem _parties = default!;
    [Dependency] private RMCPlanetSystem _planet = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private CMUFobEquipmentSystem _roofs = default!;
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    private readonly HashSet<string> _dispatched = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _dispatched.Clear());
        SubscribeLocalEvent<CMURecoveryCallerComponent, GetVerbsEvent<Verb>>(OnCallVerbs);
        SubscribeLocalEvent<CMURecoveryHatchComponent, GetVerbsEvent<Verb>>(OnBoardVerbs);
        SubscribeLocalEvent<CMURecoveryHatchComponent, BeforeDoorOpenedEvent>((_, _, args) => args.Cancel());
        SubscribeLocalEvent<CMURecoveryShuttleComponent, FTLCompletedEvent>(OnArrival);
        SubscribeLocalEvent<CMURecoveryShuttleComponent, FTLStartedEvent>(OnTakeoff);
    }

    private bool Free(EntityUid user) =>
        _mob.IsAlive(user) && !_containers.IsEntityInContainer(user) && CompOrNull<BuckleComponent>(user)?.BuckledTo == null;

    private void OnCallVerbs(Entity<CMURecoveryCallerComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (args.User != ent.Owner || !args.CanInteract || _dispatched.Contains(ent.Comp.Faction))
            return;
        args.Verbs.Add(new Verb
        {
            Text = ent.Comp.StrikeTeamBoardingTime == null
                ? Loc.GetString("cmu-recovery-request")
                : Loc.GetString("cmu-recovery-strike-request"),
            ConfirmationPopup = true,
            Act = () =>
            {
                if (ent.Comp.Deleted || !Free(ent) || _dispatched.Contains(ent.Comp.Faction)
                    || _parties.ReinforcementsBlocked(ent))
                    return;
                var xform = Transform(ent);
                if (!_planet.IsOnPlanetLevel(xform) || xform.GridUid == null || _roofs.IsUnderRoof(ent))
                {
                    _popup.PopupEntity(Loc.GetString("cmu-recovery-outside"), ent, ent);
                    return;
                }
                if (!Dispatch(ent, xform.MapID))
                    _popup.PopupEntity(Loc.GetString("cmu-recovery-busy"), ent, ent);
            },
        });
    }

    private bool Dispatch(Entity<CMURecoveryCallerComponent> caller, MapId planet)
    {
        var pads = new List<EntityUid>();
        var query = EntityQueryEnumerator<DropshipDestinationComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var pad, out var transform))
        {
            if (transform.MapID == planet && pad.Ship == null && !pad.Home &&
                pad.Destinationtype == DropshipDestinationComponent.DestinationType.Dropship &&
                !HasComp<EphemeralDropshipDestinationComponent>(uid) &&
                !HasComp<ThirdPartyDropshipReturnDestinationComponent>(uid) &&
                (string.IsNullOrEmpty(pad.FactionController) ||
                 string.Equals(pad.FactionController, "thirdparty", StringComparison.OrdinalIgnoreCase)))
                pads.Add(uid);
        }

        if (pads.Count == 0 || !_parties.TryLoadThreatDropship(caller.Comp.Shuttle,
                ThirdPartySystem.DefaultThirdPartyNavConsole, 1, out var load))
            return false;

        using (load.Preparation)
        {
            if (load.LeaderSeats.Count == 0)
                return false;
            var ship = EnsureComp<CMURecoveryShuttleComponent>(load.Grid);
            ship.Caller = caller;
            ship.ReturnPad = load.ReturnPad;
            ship.Console = load.Nav.Owner;
            ship.Seat = load.LeaderSeats[0];
            ship.StrikeTeamBoardingTime = caller.Comp.StrikeTeamBoardingTime;
            if (ship.StrikeTeamBoardingTime != null)
                ship.Squad = CompOrNull<SquadMemberComponent>(caller)?.Squad;
            Comp<ThirdPartyDropshipReturnDestinationComponent>(load.ReturnPad).RetireOnReturn = true;

            // Both flights are unmanned. Only the private charter locks its hatches to walk-ins.
            var children = Transform(load.Grid).ChildEnumerator;
            var hatches = 0;
            while (children.MoveNext(out var child))
            {
                if (HasComp<ThreatSpawnMarkerComponent>(child))
                    QueueDel(child);
                if (HasComp<DropshipNavigationComputerComponent>(child))
                {
                    var whitelist = EnsureComp<WhitelistedShuttleComponent>(child);
                    whitelist.AutoReturn = false;
                    Dirty(child, whitelist);
                    RemComp<ActivatableUIComponent>(child);
                }
                if (HasComp<DoorComponent>(child))
                {
                    if (ship.StrikeTeamBoardingTime == null)
                        EnsureComp<CMURecoveryHatchComponent>(child);
                    hatches++;
                }
            }

            if (hatches == 0)
                return false;
            if (ship.StrikeTeamBoardingTime != null)
            {
                var origin = _transform.GetWorldPosition(caller);
                pads.Sort((a, b) => Vector2.DistanceSquared(origin, _transform.GetWorldPosition(a))
                    .CompareTo(Vector2.DistanceSquared(origin, _transform.GetWorldPosition(b))));
            }
            else
                _random.Shuffle(pads);

            var permissions = Comp<WhitelistedShuttleComponent>(ship.Console);
            foreach (var zone in pads)
            {
                // As with threat ships, a neutral approach and the deep-space return
                // have different landing permissions.
                permissions.Faction = Comp<DropshipDestinationComponent>(zone).FactionController;
                Dirty(ship.Console, permissions);
                if (!_dropship.FlyTo(load.Nav, zone, null, startupTime: 4, hyperspaceTime: 15) ||
                    !HasComp<FTLComponent>(load.Grid))
                    continue;
                permissions.Faction = "thirdparty";
                Dirty(ship.Console, permissions);
                ship.LandingZone = zone;
                _parties.AcceptThreatDropship(load);
                _dispatched.Add(caller.Comp.Faction);
                _adminLogs.Add(LogType.ShuttleCalled, LogImpact.Medium,
                    $"{ToPrettyString(caller):player} called {ToPrettyString(load.Grid)} to {ToPrettyString(zone)}");
                Notify(ship, ship.StrikeTeamBoardingTime != null
                    ? "cmu-recovery-strike-dispatched"
                    : "cmu-recovery-dispatched");
                return true;
            }
            return false;
        }
    }

    private void Notify(CMURecoveryShuttleComponent ship, string key)
    {
        if (!Exists(ship.LandingZone))
            return;

        var text = Loc.GetString(key, ("zone", Name(ship.LandingZone)),
            ("seconds", (int) (ship.StrikeTeamBoardingTime?.TotalSeconds ?? 0)));
        NotifyMember(ship.Caller, text);
        if (!TryComp<SquadTeamComponent>(ship.Squad, out var squad))
            return;

        foreach (var member in squad.Members)
        {
            if (member != ship.Caller)
                NotifyMember(member, text);
        }
    }

    private void NotifyMember(EntityUid member, string text)
    {
        if (TryComp<ActorComponent>(member, out var actor))
        {
            _popup.PopupEntity(text, member, member, PopupType.Large);
            _chat.DispatchServerMessage(actor.PlayerSession, text);
        }
    }

    private void OnArrival(Entity<CMURecoveryShuttleComponent> ent, ref FTLCompletedEvent args)
    {
        var ship = ent.Comp;
        if (ship.Phase == RecoveryPhase.Inbound && CompOrNull<TransformComponent>(ship.LandingZone)?.MapUid == args.MapUid)
        {
            ship.Phase = RecoveryPhase.Boarding;
            ship.Departure = _timing.CurTime + (ship.StrikeTeamBoardingTime ?? TimeSpan.FromMinutes(7));
            Notify(ship, ship.StrikeTeamBoardingTime != null ? "cmu-recovery-strike-arrived" : "cmu-recovery-arrived");
        }
        else if (ship.Phase == RecoveryPhase.Returning && CompOrNull<TransformComponent>(ship.ReturnPad)?.MapUid == args.MapUid)
        {
            ship.Phase = RecoveryPhase.Complete;
            if (ship.StrikeTeamBoardingTime != null)
                ExtractPassengers(ent);
            else if (ship.Boarded)
                Notify(ship, "cmu-recovery-safe");
        }
    }

    private void ExtractPassengers(EntityUid grid)
    {
        // Take the manifest only on arrival in deep space, including buckled and carried passengers.
        var passengers = new HashSet<Entity<MobStateComponent>>();
        _lookup.GetGridEntities(grid, passengers);
        foreach (var (body, state) in passengers)
        {
            if (HasComp<GhostComponent>(body) || TerminatingOrDeleted(body))
                continue;

            _adminLogs.Add(LogType.RMCDropshipLaunch, LogImpact.Medium,
                $"{ToPrettyString(body):player} left aboard Lasalle extraction shuttle {ToPrettyString(grid)}");
            if (!_mob.IsDead(body, state))
                EvacuateSurvivor(body);

            QueueDel(body);
        }
    }

    private void EvacuateSurvivor(EntityUid body)
    {
        if (!_minds.TryGetMind(body, out var mindId, out var mind) || mind.OwnedEntity != body)
            return;

        EnsureComp<CMUExtractedAliveComponent>(mindId);
        var session = CompOrNull<ActorComponent>(body)?.PlayerSession;
        if (!_ticker.LobbyEnabled || mind.CurrentEntity != body
            || !_jobs.MindTryGetJob(mindId, out var job) || job.RoundForce != "WY")
        {
            if (session != null)
                _chat.DispatchServerMessage(session, Loc.GetString("cmu-recovery-strike-complete"));
            return;
        }

        if (session == null)
        {
            // A disconnected passenger should reach the same lobby on reconnect.
            _minds.WipeMind(mindId, mind);
            return;
        }

        if (session.UserId != mind.UserId)
            return;

        _ticker.Respawn(session);
        _chat.DispatchServerMessage(session, Loc.GetString("cmu-recovery-strike-lobby"));
    }

    private void OnBoardVerbs(Entity<CMURecoveryHatchComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || Transform(ent).GridUid is not { } grid ||
            !TryComp<CMURecoveryShuttleComponent>(grid, out var ship) || !CanBoard(ship, user))
            return;
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("cmu-recovery-board"),
            ConfirmationPopup = true,
            Act = () =>
            {
                if (!CanBoard(ship, user) || Transform(ent).GridUid != grid ||
                    !_interaction.InRangeUnobstructed(user, ent.Owner))
                    return;
                if (HasPassenger(user))
                {
                    _popup.PopupEntity(Loc.GetString("cmu-recovery-alone"), ent, user);
                    return;
                }

                _transform.SetCoordinates(user, Transform(ship.Seat).Coordinates);
                ship.Boarded = true;
                _popup.PopupEntity(Loc.GetString("cmu-recovery-departing"), user, user);
            },
        });
    }

    private bool CanBoard(CMURecoveryShuttleComponent ship, EntityUid user) =>
        ship.Phase == RecoveryPhase.Boarding && !ship.Boarded && ship.Caller == user &&
        _timing.CurTime < ship.Departure && Exists(ship.Seat) && Free(user);

    private bool HasPassenger(EntityUid parent)
    {
        var children = Transform(parent).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (HasComp<MobStateComponent>(child) || HasPassenger(child))
                return true;
        }
        return false;
    }

    private void OnTakeoff(Entity<CMURecoveryShuttleComponent> ent, ref FTLStartedEvent args)
    {
        // Wait until the ship has moved, or grid traversal can put people right back on it.
        if (ent.Comp.StrikeTeamBoardingTime != null
            || ent.Comp.Phase != RecoveryPhase.Returning
            || args.FromMapUid is not { } colony)
            return;

        var occupants = EntityQueryEnumerator<MobStateComponent, TransformComponent>();
        while (occupants.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.GridUid != ent.Owner || uid == ent.Comp.Caller && ent.Comp.Boarded)
                continue;
            if (CompOrNull<BuckleComponent>(uid)?.BuckledTo != null)
                _buckle.Unbuckle(uid, null);
            var position = _transform.WithEntityId(xform.Coordinates, ent.Owner).Position;
            _transform.SetCoordinates(uid, new EntityCoordinates(colony, Vector2.Transform(position, args.FTLFrom)));
        }
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<CMURecoveryShuttleComponent>();
        while (query.MoveNext(out var uid, out var ship))
        {
            if (ship.Phase != RecoveryPhase.Boarding)
                continue;

            var now = _timing.CurTime;
            if (!ship.Boarded && now < ship.Departure)
            {
                if (ship.StrikeTeamBoardingTime != null && now >= ship.NextWarning)
                {
                    var seconds = (int) Math.Ceiling((ship.Departure - now).TotalSeconds);
                    _popup.PopupEntity(Loc.GetString("cmu-recovery-strike-warning", ("seconds", seconds)),
                        uid, PopupType.LargeCaution);
                    ship.NextWarning = now + TimeSpan.FromSeconds(seconds <= 30 ? 10 : 30);
                }
                continue;
            }

            if (now < ship.RetryAt || HasComp<FTLComponent>(uid))
                continue;

            ship.RetryAt = now + TimeSpan.FromSeconds(5);
            if (TryComp<DropshipNavigationComputerComponent>(ship.Console, out var nav) && Exists(ship.ReturnPad)
                && _dropship.FlyTo((ship.Console, nav), ship.ReturnPad, null, startupTime: 4, hyperspaceTime: 15))
            {
                ship.Phase = RecoveryPhase.Returning;
                if (ship.StrikeTeamBoardingTime != null)
                    _popup.PopupEntity(Loc.GetString("cmu-recovery-strike-departing"), uid, PopupType.LargeCaution);
            }
        }
    }
}
