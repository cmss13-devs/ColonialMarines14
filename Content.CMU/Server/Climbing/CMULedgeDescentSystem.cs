using System.Numerics;
using Content.Server.CMU14.ZLevels.Core;
using Content.Shared._RMC14.Armor;
using Content.Shared._RMC14.Fireman;
using Content.Shared._RMC14.Marines.Skills;
using Content.Shared.ActionBlocker;
using Content.Shared.Buckle.Components;
using Content.Shared.Climbing.Components;
using Content.Shared.CMU14.Climbing;
using Content.Shared.CMU14.ZLevels.Core;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Content.Shared.Storage;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Content.Shared.Verbs;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Climbing;

/// <summary>Deliberate, one-floor descents. Walking off a roof never opts into a roll.</summary>
public sealed partial class CMULedgeDescentSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SkillsSystem _skills = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private CMUZLevelsSystem _zLevels = default!;

    private static readonly EntProtoId<SkillDefinitionComponent> Endurance = "RMCSkillEndurance";
    private static readonly (Direction Direction, string Name)[] Directions =
    [
        (Direction.North, "cmu-ledge-north"),
        (Direction.East, "cmu-ledge-east"),
        (Direction.South, "cmu-ledge-south"),
        (Direction.West, "cmu-ledge-west"),
    ];

    // Keep the body just inside the lower map. Only a completed grip reduces the remaining drop.
    private const float LedgeHeight = 0.99f;
    private const float ReleaseHeight = 0.25f;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMULedgeClimberComponent, GetVerbsEvent<Verb>>(OnGetVerbs);
        SubscribeLocalEvent<CMULedgeDescentComponent, MoveInputEvent>(OnMoveInput);
        SubscribeLocalEvent<CMULedgeDescentComponent, CMULedgeDescentDoAfterEvent>(OnClimbDown);
        SubscribeLocalEvent<CMULedgeDescentComponent, CMUZBeforeMovementEvent>(OnBeforeMovement);
        SubscribeLocalEvent<CMULedgeDescentComponent, CMUZLevelHitEvent>(OnImpact, before: [typeof(CMUZLevelsSystem)]);
        SubscribeLocalEvent<CMUZFallingComponent, ComponentShutdown>(OnFallEnded);
    }

    private void OnGetVerbs(Entity<CMULedgeClimberComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (args.User != ent.Owner || !args.CanAccess || !args.CanInteract)
            return;

        if (TryComp<CMULedgeDescentComponent>(ent, out var descent))
        {
            if (descent.Grip is { } grip)
            {
                args.Verbs.Add(new Verb
                {
                    Text = Loc.GetString("cmu-ledge-release"),
                    Message = Loc.GetString("cmu-ledge-release-tip"),
                    Act = () => _doAfter.Cancel(grip),
                });
            }

            return;
        }

        if (!CanStart(ent))
            return;

        var free = _hands.ActiveHandIsEmpty(ent.Owner);
        var recovery = GetRollRecovery(ent);
        foreach (var (direction, key) in Directions)
        {
            if (!TryGetLanding(ent, direction, out _))
                continue;

            var name = Loc.GetString(key);
            args.Verbs.Add(new Verb
            {
                Text = Loc.GetString("cmu-ledge-climb", ("direction", name)),
                Disabled = !free,
                Message = Loc.GetString(free ? "cmu-ledge-climb-tip" : "cmu-ledge-free-hand"),
                Act = () => Start(ent, direction, roll: false),
            });

            if (recovery == null)
                continue;

            var loaded = recovery > ent.Comp.RollRecovery;
            args.Verbs.Add(new Verb
            {
                Text = Loc.GetString("cmu-ledge-roll", ("direction", name)),
                Message = Loc.GetString(loaded ? "cmu-ledge-roll-loaded" : "cmu-ledge-roll-light"),
                Act = () => Start(ent, direction, roll: true),
            });
        }
    }

    private bool CanAct(EntityUid user)
    {
        return _blocker.CanMove(user) && _blocker.CanInteract(user, null)
            && _mobState.IsAlive(user) && !_standing.IsDown(user)
            && TryComp<ClimbingComponent>(user, out var climb) && climb.CanClimb && !climb.IsClimbing
            && !HasComp<ThrownItemComponent>(user) && !_zLevels.IsZHovering(user)
            && !(TryComp<BuckleComponent>(user, out var buckle) && buckle.Buckled)
            && !(TryComp<PullableComponent>(user, out var pulled) && pulled.BeingPulled)
            && !(TryComp<PullerComponent>(user, out var puller) && puller.Pulling != null)
            && !(TryComp<CanFiremanCarryComponent>(user, out var carry) && carry.Carrying != null);
    }

    private bool CanStart(EntityUid user)
    {
        return !TerminatingOrDeleted(user) && !HasComp<CMULedgeDescentComponent>(user)
            && !_zLevels.IgnoresFallDamage(user)
            && TryComp<CMUZPhysicsComponent>(user, out var z) && _zLevels.CanUseZPhysics((user, z))
            && MathF.Abs(z.Velocity) < 0.01f && MathF.Abs(z.LocalPosition) < 0.01f
            && TryComp<PhysicsComponent>(user, out var body) && body.BodyStatus == BodyStatus.OnGround
            && CanAct(user) && _zLevels.IsStandableAtWorldPosition((user, z), _transform.GetWorldPosition(user));
    }

    private bool TryGetLanding(EntityUid user, Direction direction, out MapCoordinates landing)
    {
        landing = default;
        var xform = Transform(user);
        if (xform.GridUid is not { } gridId || !TryComp<MapGridComponent>(gridId, out var grid)
            || xform.MapUid is not { } map || !HasComp<CMUZLevelMapComponent>(map))
            return false;

        var origin = _transform.GetMapCoordinates(user);
        var tile = _map.WorldToTile(gridId, grid, origin.Position) + direction.ToIntVec();
        var edge = _map.GridTileToWorld(gridId, grid, tile);
        const CollisionGroup mask = CollisionGroup.MobMask | CollisionGroup.BarricadeImpassable;
        return !_zLevels.IsStandableAtWorldPosition(user, edge.Position)
            && _zLevels.TryProjectToZMap(map, -1, edge.Position, out landing, out var lower)
            && !_zLevels.IsCeiled(lower.Value, edge.Position, CMUZCeilingMode.FallThrough)
            && _interaction.InRangeUnobstructed(origin, edge, 1.5f, mask)
            && _zLevels.HasRoomAt(user, edge)
            && _zLevels.HasClimbLanding(user, lower.Value, landing.Position, 0f);
    }

    private TimeSpan? GetRollRecovery(Entity<CMULedgeClimberComponent> ent)
    {
        if (_skills.GetSkill(ent.Owner, Endurance) < ent.Comp.RollEndurance)
            return null;

        var armor = new RefreshArmorSpeedTierEvent(SlotFlags.OUTERCLOTHING);
        RaiseLocalEvent(ent.Owner, ref armor);
        if (armor.SpeedTier == "heavy")
            return null;

        var pack = _inventory.TryGetSlotEntity(ent.Owner, "back", out var back) && HasComp<StorageComponent>(back);
        return pack || armor.SpeedTier == "medium" ? ent.Comp.LoadedRollRecovery : ent.Comp.RollRecovery;
    }

    private void Start(Entity<CMULedgeClimberComponent> ent, Direction direction, bool roll)
    {
        var user = ent.Owner;
        if (!CanStart(user) || !TryGetLanding(user, direction, out var landing))
            return;

        DoAfterId? grip = null;
        TimeSpan? recovery = null;
        if (roll)
        {
            recovery = GetRollRecovery(ent);
            if (recovery == null)
                return;
        }
        else
        {
            // A rejected action must leave the player on the roof. Check movement at the landing
            // because the do-after starts on a different map.
            var args = new DoAfterArgs(EntityManager, user, ent.Comp.ClimbDownTime,
                new CMULedgeDescentDoAfterEvent(), user)
            {
                BreakOnDamage = true,
                NeedHand = true,
                NeedFreeHand = true,
                DuplicateCondition = DuplicateConditions.SameEvent,
            };
            if (!_doAfter.TryStartDoAfter(args, out grip))
                return;
        }

        var origin = _transform.GetMapCoordinates(user);
        if (!_zLevels.TryMove(user, -1, worldPosition: landing.Position))
        {
            _doAfter.Cancel(grip);
            return;
        }

        _physics.SetLinearVelocity(user, Vector2.Zero);
        var facing = roll ? landing.Position - origin.Position : origin.Position - landing.Position;
        _transform.SetWorldRotation(user, Angle.FromWorldVec(facing));
        if (!roll && !_doAfter.IsRunning(grip))
        {
            // Instant do-afters complete synchronously, before the move.
            _zLevels.SetZLocalPosition(user, ReleaseHeight);
            return;
        }

        var descent = AddComp<CMULedgeDescentComponent>(user);
        descent.Origin = origin;
        descent.Landing = landing;
        descent.Grip = grip;
        descent.RollRecovery = recovery;
        _zLevels.SetZLocalPosition(user, LedgeHeight);
        if (!roll)
            _popup.PopupEntity(Loc.GetString("cmu-ledge-hang"), user, user);
    }

    private void OnMoveInput(Entity<CMULedgeDescentComponent> ent, ref MoveInputEvent args)
    {
        if (args.HasDirectionalMovement && ent.Comp.Grip != null)
            _doAfter.Cancel(ent.Comp.Grip);
    }

    private bool StillAtLedge(Entity<CMULedgeDescentComponent> ent)
    {
        return ent.Comp.Landing.InRange(_transform.GetMapCoordinates(ent), 0.3f)
            && CanAct(ent) && Transform(ent).MapUid is { } map
            && _zLevels.TryMapUp(map, out var upper) && Transform(upper.Value).MapID == ent.Comp.Origin.MapId
            && _zLevels.HasClimbLanding(ent, upper.Value, ent.Comp.Origin.Position, 0f)
            && !_zLevels.IsCeiled(map, ent.Comp.Landing.Position, CMUZCeilingMode.FallThrough);
    }

    private void OnBeforeMovement(Entity<CMULedgeDescentComponent> ent, ref CMUZBeforeMovementEvent args)
    {
        if (ent.Comp.Grip == null)
        {
            if (!ent.Comp.Landing.InRange(_transform.GetMapCoordinates(ent), 0.5f) || !CanAct(ent))
                RemComp<CMULedgeDescentComponent>(ent);
            return;
        }

        if (!_doAfter.IsRunning(ent.Comp.Grip))
            RemComp<CMULedgeDescentComponent>(ent);
        else if (!StillAtLedge(ent))
            _doAfter.Cancel(ent.Comp.Grip);
        else
            args.Held = true;
    }

    private void OnClimbDown(Entity<CMULedgeDescentComponent> ent, ref CMULedgeDescentDoAfterEvent args)
    {
        if (args.Handled || args.DoAfter.Id != ent.Comp.Grip)
            return;

        args.Handled = true;
        var safe = !args.Cancelled && StillAtLedge(ent)
            && Transform(ent).MapUid is { } map && TryComp<CMUZLevelMapComponent>(map, out var level)
            && _zLevels.HasClimbLanding(ent, (map, level), ent.Comp.Landing.Position, 0f);
        RemComp<CMULedgeDescentComponent>(ent);
        if (safe)
            _zLevels.SetZLocalPosition(ent.Owner, ReleaseHeight);
        else
            _popup.PopupEntity(Loc.GetString("cmu-ledge-fall"), ent.Owner, ent.Owner, PopupType.SmallCaution);
    }

    private void OnImpact(Entity<CMULedgeDescentComponent> ent, ref CMUZLevelHitEvent args)
    {
        if (ent.Comp.RollRecovery is not { } recovery)
            return;

        var landing = ent.Comp.Landing;
        RemComp<CMULedgeDescentComponent>(ent);
        if (args.ZJump || _zLevels.IgnoresFallDamage(ent) || !landing.InRange(_transform.GetMapCoordinates(ent), 0.5f)
            || !CanAct(ent) || !TryComp<CMULedgeClimberComponent>(ent, out var climber)
            || GetRollRecovery((ent, climber)) is not { } current)
            return;

        // Shedding a pack mid-fall cannot shorten the recovery promised at takeoff.
        if (current > recovery)
            recovery = current;
        if (!_stun.TryKnockdown(ent.Owner, recovery, drop: false))
            return;

        args.Rolled = true;
        RaiseNetworkEvent(new CMULedgeRollEvent(GetNetEntity(ent.Owner)), Filter.Pvs(ent.Owner));
    }

    private void OnFallEnded(Entity<CMUZFallingComponent> ent, ref ComponentShutdown args)
    {
        // A hover, teleport or change of support can end a fall without a hit.
        if (!TryComp<CMULedgeDescentComponent>(ent, out var descent) || TerminatingOrDeleted(ent))
            return;

        var grip = descent.Grip;
        RemComp<CMULedgeDescentComponent>(ent);
        _doAfter.Cancel(grip);
    }
}
