using System.Numerics;
using System.Linq;
using Content.Shared._RMC14.Actions;
using Content.Shared._RMC14.Armor;
using Content.Shared._RMC14.Atmos;
using Content.Shared._RMC14.Aura;
using Content.Shared._RMC14.CameraShake;
using Content.Shared._RMC14.Damage.ObstacleSlamming;
using Content.Shared._RMC14.Marines;
using Content.Shared._RMC14.Pulling;
using Content.Shared._RMC14.Stun;
using Content.Shared._RMC14.Tackle;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Construction;
using Content.Shared._RMC14.Xenonids.Egg;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.HiveLeader;
using Content.Shared._RMC14.Xenonids.Pheromones;
using Content.Shared._RMC14.Xenonids.Plasma;
using Content.Shared._RMC14.Xenonids.Weeds;
using Content.Shared.Buckle.Components;
using Content.Shared.CMU14.Yautja;
using Content.Shared.Coordinates;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Jittering;
using Content.Shared.Maps;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Random;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;

namespace Content.Shared.CMU14.Xenonids.Queen;

/// <summary>
/// Ovipositor-only support abilities adapted from CMSS13 PR #13511.
/// </summary>
public sealed partial class CMUQueenOvipositorAbilitySystem : EntitySystem
{
    private const string CrusherRoleId = "CMXenoCrusher";
    private const string DefenderRoleId = "CMXenoDefender";
    private const string DespoilerRoleId = "RMCXenoDespoiler";
    private const string QueenRoleId = "CMXenoQueen";
    private const string CarrierRoleId = "CMXenoCarrier";
    private const string HedgehogRavagerPrototypeId = "RMCXenoRavagerHedgehog";
    private const string ValkyriePraetorianPrototypeId = "RMCXenoPraetorianValkyrie";

    private static readonly SoundSpecifier WeedRippleCastSound = new SoundCollectionSpecifier("RMCResinBuild");
    private static readonly SoundSpecifier WeedRippleImpactSound = new SoundPathSpecifier("/Audio/CMU14/Xeno/alien_weed_ripple.ogg");
    private static readonly TimeSpan WeedRippleTelegraphDuration = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan WeedRippleActiveDuration = TimeSpan.FromSeconds(0.2);
    private static readonly TimeSpan WeedRippleShockwaveDuration = TimeSpan.FromSeconds(0.45);
    private static readonly TimeSpan WeedRippleKnockdownDuration = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan WeedRippleHiveKnockdownDuration = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan WeedRippleDazeDuration = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan WeedRippleHiveDazeDuration = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan WeedRippleSlowDuration = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan WeedRippleHiveSlowDuration = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan WeedRippleImmunityDuration = TimeSpan.FromSeconds(4);

    private const int WeedRippleRegularRadius = 2;
    private const int WeedRippleHiveRadius = 3;

    private const int ReclamationPulseRegularRadius = 3;
    private const int ReclamationPulseHiveRadius = 4;
    private const float ReclamationRegularSlowdownReduction = 0.50f;
    private const float ReclamationHiveSlowdownReduction = 0.75f;
    private static readonly TimeSpan ReclamationPulseTelegraphDuration = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ReclamationPulseDuration = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ReclamationPulseHiveDuration = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan ReclamationLeaderBurstDuration = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan ReclamationNoticeCooldown = TimeSpan.FromSeconds(12);
    private static readonly Color ReclamationOutlineColor = Color.FromHex("#76FF76");

    private const int AegisMaxNodes = 3;
    private const int AegisPlasmaCost = 350;
    private const int AegisWardingArmorBonus = 10;
    private const int AegisWardingHiveArmorBonus = 15;
    private const int AegisWardingCappedArmorBonus = 5;
    private const int AegisWardingExtinguishStacksPerSecond = 2;
    private const float AegisFrenzyDamageMultiplier = 1.2f;
    private const float AegisFrenzyHiveDamageMultiplier = 1.3f;
    private const int AegisFrenzyMaxTackleReduction = 1;
    private const float AegisRegularPlasmaRegenFraction = 0.02f;
    private const float AegisHivePlasmaRegenFraction = 0.03f;
    private const float AegisIdlePlasmaMultiplier = 0.5f;
    private const float AegisIdleHealthMultiplier = 0.25f;
    private const int AegisRegularPheromoneRange = 12;
    private const int AegisHivePheromoneRange = 14;
    private const int AegisRegularPheromoneStrength = 2;
    private const int AegisHivePheromoneStrength = 3;
    private const int AegisWeedRegrowthRadius = 7;
    private static readonly TimeSpan AegisBuildTelegraphDuration = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan AegisWeedRegrowthInterval = TimeSpan.FromSeconds(60);

    private static readonly (Vector2i DirA, Vector2i DirB)[] ClosingBloomAxes =
    [
        (new Vector2i(1, 0), new Vector2i(-1, 0)),
        (new Vector2i(0, 1), new Vector2i(0, -1)),
    ];

    private static readonly Vector2i[] CardinalOffsets =
    [
        new(1, 0),
        new(-1, 0),
        new(0, 1),
        new(0, -1),
    ];

    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private CMArmorSystem _armor = default!;
    [Dependency] private SharedAuraSystem _aura = default!;
    [Dependency] private RMCCameraShakeSystem _cameraShake = default!;
    [Dependency] private RMCDazedSystem _dazed = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedRMCFlammableSystem _flammable = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MobThresholdSystem _mobThresholds = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private RMCObstacleSlammingSystem _obstacleSlamming = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private XenoPlasmaSystem _plasma = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedRMCActionsSystem _rmcActions = default!;
    [Dependency] private RMCSizeStunSystem _sizeStun = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private SharedJitteringSystem _jitter = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private TurfSystem _turf = default!;
    [Dependency] private MovementSpeedModifierSystem _movement = default!;
    [Dependency] private SharedXenoHiveSystem _hive = default!;
    [Dependency] private XenoSystem _xeno = default!;
    [Dependency] private SharedXenoPheromonesSystem _pheromones = default!;
    [Dependency] private SharedXenoWeedsSystem _weeds = default!;

    private readonly HashSet<EntityUid> _nearby = new();
    private readonly HashSet<EntityUid> _aegisRecoveryTargets = new();
    private readonly HashSet<EntityUid> _aegisAuraTargets = new();
    private readonly HashSet<EntityUid> _aegisPassiveRegenTargets = new();
    private readonly Dictionary<EntityUid, (XenoPheromones Pheromones, bool IsHive)> _aegisBestAura = new();
    private TimeSpan _nextAegisBuffUpdate;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUQueenOvipositorAbilityComponent, CMUQueenWeedRippleActionEvent>(OnWeedRipple);
        SubscribeLocalEvent<CMUQueenOvipositorAbilityComponent, CMUQueenClosingBloomActionEvent>(OnClosingBloom);
        SubscribeLocalEvent<CMUQueenOvipositorAbilityComponent, CMUQueenReclamationPulseActionEvent>(OnReclamationPulse);
        SubscribeLocalEvent<CMUQueenOvipositorAbilityComponent, CMUQueenBroodAegisActionEvent>(OnBroodAegis);
        SubscribeLocalEvent<CMUQueenReclamationPulseComponent, PullSlowdownAttemptEvent>(OnPulsePullSlowdown);
        SubscribeLocalEvent<CMUQueenReclamationPulseComponent, ComponentRemove>(OnPulseRemoved);
        SubscribeLocalEvent<CMUQueenRippleSlowComponent, RefreshMovementSpeedModifiersEvent>(OnRippleSlowSpeed);
        SubscribeLocalEvent<CMUQueenRippleSlowComponent, ComponentRemove>(OnRippleSlowRemoved);
        SubscribeLocalEvent<CMUQueenResinLatticeComponent, PreventCollideEvent>(OnLatticePreventCollide);
        SubscribeLocalEvent<CMUQueenResinLatticeComponent, ExaminedEvent>(OnLatticeExamined);
        SubscribeLocalEvent<CMUQueenBroodAegisComponent, ExaminedEvent>(OnBroodAegisExamined);
        SubscribeLocalEvent<CMUQueenBroodAegisRecoveryBuffComponent, ComponentRemove>(OnAegisRecoveryBuffRemoved);
        SubscribeLocalEvent<CMUQueenBroodAegisAuraComponent, ComponentRemove>(OnAegisAuraRemoved);
        SubscribeLocalEvent<CMUQueenBroodAegisAuraComponent, CMGetArmorEvent>(OnAegisGetArmor);
        SubscribeLocalEvent<CMUQueenBroodAegisAuraComponent, GetMeleeDamageEvent>(OnAegisGetMeleeDamage);
        SubscribeLocalEvent<CMUQueenBroodAegisAuraComponent, RMCGetTackleEvent>(OnAegisGetTackle);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_net.IsClient)
            return;

        var queens = EntityQueryEnumerator<CMUQueenOvipositorAbilityComponent>();
        while (queens.MoveNext(out var queen, out var abilities))
        {
            if (abilities.ClosingBloomAnchor == null || _timing.CurTime < abilities.ClosingBloomAnchorExpiresAt)
                continue;

            abilities.ClosingBloomAnchor = null;
            abilities.ClosingBloomAnchorExpiresAt = TimeSpan.Zero;
        }

        var bloomGrowths = EntityQueryEnumerator<CMUQueenClosingBloomGrowthComponent>();
        while (bloomGrowths.MoveNext(out var growthEntity, out var growth))
        {
            if (!IsQueenOvipositorValid(growth.Queen))
            {
                if (growth.MarkerFx is { } marker && Exists(marker))
                    QueueDel(marker);

                RemComp<CMUQueenClosingBloomGrowthComponent>(growthEntity);
                QueueDel(growthEntity);
                continue;
            }

            if (_timing.CurTime < growth.ResolvesAt)
                continue;

            var growthCoords = growthEntity.ToCoordinates();
            if (!IsTileBlockedByImpassable(growthCoords))
            {
                var lattice = SpawnAtPosition(growth.Lifetime.TotalSeconds > 10 ? "CMUQueenResinLatticeHive" : "CMUQueenResinLattice", growthCoords);
                EnsureComp<CMUQueenResinLatticeComponent>(lattice);
                EnsureComp<TimedDespawnComponent>(lattice).Lifetime = (float) growth.Lifetime.TotalSeconds;
                _hive.SetSameHive(growth.Queen, lattice);
                SpawnAtPosition("CMUQueenClosingBloomFx", growthCoords);
            }

            RemComp<CMUQueenClosingBloomGrowthComponent>(growthEntity);
            QueueDel(growthEntity);
        }

        var aegisGrowths = EntityQueryEnumerator<CMUQueenBroodAegisGrowthComponent>();
        while (aegisGrowths.MoveNext(out var growthEntity, out var growth))
        {
            var growthCoords = SnapToTileCenter(growthEntity.ToCoordinates());
            if (!IsQueenOvipositorValid(growth.Queen) ||
                !OnSameHiveWeeds(growth.Queen, growthCoords) ||
                IsTileBlockedByImpassable(growthCoords))
            {
                if (growth.TelegraphFx is { } fx && Exists(fx))
                    QueueDel(fx);

                RemComp<CMUQueenBroodAegisGrowthComponent>(growthEntity);
                QueueDel(growthEntity);
                continue;
            }

            if (_timing.CurTime < growth.ResolvesAt)
                continue;

            if (CountExistingAegisNodes(growth.Queen) < AegisMaxNodes &&
                FindFriendlyAegisAt(growth.Queen, growthCoords) == null)
            {
                SpawnBroodAegisNode(growth.Queen, growthCoords);
            }

            RemComp<CMUQueenBroodAegisGrowthComponent>(growthEntity);
            QueueDel(growthEntity);
        }

        var ripples = EntityQueryEnumerator<CMUQueenWeedRippleTelegraphComponent>();
        while (ripples.MoveNext(out var uid, out var ripple))
        {
            if (!ripple.Activated && (!IsQueenOvipositorValid(ripple.Queen) || !PruneClearedRippleTiles(uid, ripple)))
            {
                RemComp<CMUQueenWeedRippleTelegraphComponent>(uid);
                QueueDel(uid);
                continue;
            }

            if (_timing.CurTime < ripple.ResolvesAt)
                continue;

            var coords = SnapToTileCenter(uid.ToCoordinates());
            var origin = _transform.GetMapCoordinates(uid);
            var tileRadius = ripple.IsHiveWeeds ? WeedRippleHiveRadius : WeedRippleRegularRadius;

            if (!ripple.Activated)
            {
                ripple.Activated = true;
                Dirty(uid, ripple);

                if (ripple.BoundWeeds.ContainsKey(ripple.CenterTile))
                {
                    SpawnAtPosition(ripple.IsHiveWeeds ? "CMUQueenWeedRippleHiveShockWaveFx" : "CMUQueenWeedRippleShockWaveFx", coords);
                    _audio.PlayPvs(WeedRippleImpactSound, coords);
                }
            }

            if (_timing.CurTime <= ripple.ExpiresAt &&
                IsQueenOvipositorValid(ripple.Queen) &&
                PruneClearedRippleTiles(uid, ripple) &&
                _transform.GetGrid(coords) is { } rippleGridUid &&
                TryComp<MapGridComponent>(rippleGridUid, out var rippleGrid))
            {
                _nearby.Clear();
                _lookup.GetEntitiesInRange(coords, tileRadius * 1.5f + 0.5f, _nearby);
                foreach (var target in _nearby)
                {
                    if (!HasComp<MarineComponent>(target) || _mobState.IsDead(target))
                        continue;

                    if (TryComp<CMUQueenWeedRippleImmunityComponent>(target, out var existingImmunity) &&
                        _timing.CurTime < existingImmunity.ExpiresAt)
                    {
                        continue;
                    }

                    var targetCoords = SnapToTileCenter(_transform.GetMoverCoordinates(target));
                    if (targetCoords.EntityId != rippleGridUid)
                        continue;

                    var targetTile = _map.CoordinatesToTile(rippleGridUid, rippleGrid, targetCoords);
                    if (!ripple.BoundWeeds.TryGetValue(targetTile, out var boundWeed))
                        continue;

                    var targetMap = _transform.GetMapCoordinates(target);
                    if (IsRippleLineBlocked(origin, targetMap, ripple.Queen))
                        continue;

                    var targetHiveWeeds = HasComp<HiveWeedsComponent>(boundWeed);
                    var isYautja = HasComp<YautjaComponent>(target);

                    var immunity = EnsureComp<CMUQueenWeedRippleImmunityComponent>(target);
                    immunity.ExpiresAt = _timing.CurTime + WeedRippleImmunityDuration;
                    Dirty(target, immunity);

                    // CMU14 balance: Yautja are slowed and dazed by Weed Ripple, but are immune to its knockdown and push.
                    if (!isYautja)
                        _stun.TryKnockdown(target, targetHiveWeeds ? WeedRippleHiveKnockdownDuration : WeedRippleKnockdownDuration, true);

                    _dazed.TryDaze(target, targetHiveWeeds ? WeedRippleHiveDazeDuration : WeedRippleDazeDuration, refresh: true, stutter: true);

                    var slow = EnsureComp<CMUQueenRippleSlowComponent>(target);
                    slow.ExpiresAt = _timing.CurTime + (targetHiveWeeds ? WeedRippleHiveSlowDuration : WeedRippleSlowDuration);
                    Dirty(target, slow);
                    _movement.RefreshMovementSpeedModifiers(target);

                    _cameraShake.ShakeCamera(target, targetHiveWeeds ? 10 : 6, 1);

                    var targetXform = Transform(target);
                    var isBuckled = TryComp<BuckleComponent>(target, out var buckle) && buckle.Buckled;
                    if (!isYautja && !targetXform.Anchored && !isBuckled)
                    {
                        var targetPos = targetMap.Position;
                        var pushOrigin = origin;
                        if ((targetPos - origin.Position).LengthSquared() < 0.001f)
                        {
                            var fallbackDir = _random.NextAngle().ToVec();
                            pushOrigin = new MapCoordinates(targetPos - fallbackDir, origin.MapId);
                        }

                        _obstacleSlamming.MakeImmune(target);
                        _sizeStun.KnockBack(target, pushOrigin, 1f, 1f, 8f, ignoreSize: true);
                    }
                }
            }

            if (_timing.CurTime >= ripple.VisualExpiresAt)
            {
                RemComp<CMUQueenWeedRippleTelegraphComponent>(uid);
                QueueDel(uid);
            }
        }

        var pulseZones = EntityQueryEnumerator<CMUQueenReclamationPulseZoneComponent>();
        while (pulseZones.MoveNext(out var zoneUid, out var zone))
        {
            if (!zone.Activated && !IsQueenOvipositorValid(zone.Queen))
            {
                foreach (var marker in zone.TileMarkers)
                {
                    if (Exists(marker))
                        QueueDel(marker);
                }

                RemComp<CMUQueenReclamationPulseZoneComponent>(zoneUid);
                QueueDel(zoneUid);
                continue;
            }

            if (_timing.CurTime >= zone.ExpiresAt || !Exists(zone.Queen))
            {
                RemComp<CMUQueenReclamationPulseZoneComponent>(zoneUid);
                QueueDel(zoneUid);
                continue;
            }

            if (_timing.CurTime < zone.ActivatesAt)
                continue;

            var zoneCoords = SnapToTileCenter(zoneUid.ToCoordinates());
            var zoneOrigin = _transform.GetMapCoordinates(zoneUid);

            if (!zone.Activated)
            {
                zone.Activated = true;
                Dirty(zoneUid, zone);

                var remainingSeconds = (float) Math.Max(0.1, (zone.ExpiresAt - _timing.CurTime).TotalSeconds);
                foreach (var tileCoord in zone.TileCoordinates)
                {
                    var fx = SpawnAtPosition("CMUQueenReclamationPulseFx", tileCoord);
                    EnsureComp<TimedDespawnComponent>(fx).Lifetime = remainingSeconds;
                }

                _audio.PlayPvs(new SoundCollectionSpecifier("XenoMove"), zoneCoords);
                ReleaseMapWideLeaderBursts(zone.Queen, zoneOrigin.MapId);
            }

            var reduction = zone.IsHiveWeeds ? ReclamationHiveSlowdownReduction : ReclamationRegularSlowdownReduction;
            _nearby.Clear();
            _lookup.GetEntitiesInRange(zoneCoords, zone.Radius * 1.5f + 0.5f, _nearby);
            foreach (var target in _nearby)
            {
                if (!HasComp<XenoComponent>(target) || _mobState.IsDead(target) || !_hive.FromSameHive(zone.Queen, target))
                    continue;

                var targetCoords = SnapToTileCenter(_transform.GetMoverCoordinates(target));
                if (targetCoords.EntityId != zoneCoords.EntityId)
                    continue;

                var delta = targetCoords.Position - zoneCoords.Position;
                var tileDist = Math.Max(Math.Abs((int) MathF.Round(delta.X)), Math.Abs((int) MathF.Round(delta.Y)));
                if (tileDist > zone.Radius)
                    continue;

                if (IsRippleLineBlocked(zoneOrigin, _transform.GetMapCoordinates(target), zone.Queen))
                    continue;

                ApplyReclamationBuff(target, TimeSpan.FromSeconds(0.35), reduction);
            }
        }

        var pulseTargets = EntityQueryEnumerator<CMUQueenReclamationPulseComponent>();
        while (pulseTargets.MoveNext(out var target, out var pulse))
        {
            if (_timing.CurTime < pulse.ExpiresAt)
                continue;

            RemComp<CMUQueenReclamationPulseComponent>(target);
        }

        var slowTargets = EntityQueryEnumerator<CMUQueenRippleSlowComponent>();
        while (slowTargets.MoveNext(out var target, out var slow))
        {
            if (_timing.CurTime >= slow.ExpiresAt)
                RemComp<CMUQueenRippleSlowComponent>(target);
        }

        var immuneTargets = EntityQueryEnumerator<CMUQueenWeedRippleImmunityComponent>();
        while (immuneTargets.MoveNext(out var target, out var immunity))
        {
            if (_timing.CurTime >= immunity.ExpiresAt)
                RemComp<CMUQueenWeedRippleImmunityComponent>(target);
        }

        var aegises = EntityQueryEnumerator<CMUQueenBroodAegisComponent, XenoPheromonesObjectComponent>();
        while (aegises.MoveNext(out var node, out var aegis, out var pheroObject))
        {
            if (!TryComp<XenoPheromonesComponent>(node, out var phero))
                continue;

            var onHiveWeeds = OnHiveWeeds(node.ToCoordinates());
            var desiredRange = onHiveWeeds ? AegisHivePheromoneRange : AegisRegularPheromoneRange;
            var desiredMult = FixedPoint2.New(onHiveWeeds ? AegisHivePheromoneStrength : AegisRegularPheromoneStrength);
            _pheromones.SetPheromonesRangeAndMultiplier((node, phero), desiredRange, desiredMult);

            if (aegis.Queen is { } queen &&
                IsQueenOvipositorValid(queen) &&
                TryComp<XenoActivePheromonesComponent>(queen, out var queenActive))
            {
                if (pheroObject.Pheromones != queenActive.Pheromones || !HasComp<XenoActivePheromonesComponent>(node))
                {
                    pheroObject.Pheromones = queenActive.Pheromones;
                    Dirty(node, pheroObject);
                    _pheromones.DeactivatePheromones((node, phero));
                    _pheromones.TryActivatePheromonesObject((node, pheroObject));
                }

                _appearance.SetData(node, CMUQueenBroodAegisVisuals.Active, true);
            }
            else
            {
                if (HasComp<XenoActivePheromonesComponent>(node))
                    _pheromones.DeactivatePheromones((node, phero));

                _appearance.SetData(node, CMUQueenBroodAegisVisuals.Active, false);
            }
        }

        var regrowthNodes = EntityQueryEnumerator<CMUQueenBroodAegisComponent>();
        while (regrowthNodes.MoveNext(out var node, out var aegis))
        {
            if (_timing.CurTime < aegis.NextWeedRegrowth)
                continue;

            aegis.NextWeedRegrowth = _timing.CurTime + AegisWeedRegrowthInterval;
            Dirty(node, aegis);

            RegrowNearbyWeeds(node, aegis);
        }

        if (_timing.CurTime >= _nextAegisBuffUpdate)
        {
            _nextAegisBuffUpdate = _timing.CurTime + TimeSpan.FromSeconds(1);
            UpdateAegisAuraBuffs();
        }
    }

    private void OnWeedRipple(Entity<CMUQueenOvipositorAbilityComponent> queen, ref CMUQueenWeedRippleActionEvent args)
    {
        if (args.Handled || !IsQueenOvipositorValid(queen))
            return;

        var target = SnapToTileCenter(args.Target);
        if (!OnSameHiveWeeds(queen, target))
        {
            _popup.PopupCoordinates(Loc.GetString("cmu-xeno-queen-ovi-ripple-focus-fail"), target, queen, PopupType.MediumCaution);
            return;
        }

        if (!_rmcActions.TryUseAction(args))
            return;

        args.Handled = true;
        if (_net.IsClient)
            return;

        var hiveWeeds = OnHiveWeeds(target);
        var tileRadius = hiveWeeds ? WeedRippleHiveRadius : WeedRippleRegularRadius;
        var telegraph = SpawnAtPosition(null, target);
        var component = EnsureComp<CMUQueenWeedRippleTelegraphComponent>(telegraph);
        component.Queen = queen;
        component.IsHiveWeeds = hiveWeeds;
        component.StartedAt = _timing.CurTime;
        component.ResolvesAt = _timing.CurTime + WeedRippleTelegraphDuration;
        component.ExpiresAt = component.ResolvesAt + WeedRippleActiveDuration;
        component.VisualExpiresAt = component.ResolvesAt + WeedRippleShockwaveDuration;
        component.Radius = tileRadius;
        PopulateWeedRippleTiles(queen, target, tileRadius, component);
        Dirty(telegraph, component);
        _audio.PlayPvs(WeedRippleCastSound, target);
        _popup.PopupCoordinates(Loc.GetString("cmu-xeno-queen-ovi-ripple-warning"), target, queen, PopupType.LargeCaution);
    }

    private void OnClosingBloom(Entity<CMUQueenOvipositorAbilityComponent> queen, ref CMUQueenClosingBloomActionEvent args)
    {
        if (args.Handled || !IsQueenOvipositorValid(queen))
            return;

        var target = SnapToTileCenter(args.Target);
        if (queen.Comp.ClosingBloomAnchor is not { } anchor || _timing.CurTime >= queen.Comp.ClosingBloomAnchorExpiresAt)
        {
            queen.Comp.ClosingBloomAnchor = null;

            // Single-click auto-routing when targeting an open weed tile (matches PR #13511).
            if (!IsClosingBloomAnchor(queen, target))
            {
                if (OnSameHiveWeeds(queen, target) &&
                    !IsTileBlockedByImpassable(target) &&
                    TryFindClosingBloomAutoRoute(queen, target, out var autoAnchor, out var autoEnd))
                {
                    TryCastClosingBloomLine(queen, autoAnchor, autoEnd, ref args);
                    return;
                }

                _popup.PopupCoordinates(Loc.GetString("cmu-xeno-queen-ovi-bloom-anchor-fail"), target, queen, PopupType.MediumCaution);
                return;
            }

            queen.Comp.ClosingBloomAnchor = target;
            queen.Comp.ClosingBloomAnchorExpiresAt = _timing.CurTime + TimeSpan.FromSeconds(10);
            if (!_net.IsClient)
                SpawnAtPosition("CMUQueenClosingBloomAnchorFx", target);
            _popup.PopupCoordinates(Loc.GetString("cmu-xeno-queen-ovi-bloom-select-end"), target, queen, PopupType.Medium);
            return;
        }

        if (anchor.EntityId != target.EntityId)
        {
            _popup.PopupCoordinates(Loc.GetString("cmu-xeno-queen-ovi-bloom-same-grid"), target, queen, PopupType.MediumCaution);
            return;
        }

        var delta = target.Position - anchor.Position;
        if (delta.LengthSquared() < 1f)
        {
            ClearClosingBloomAnchor(queen);
            _popup.PopupCoordinates(Loc.GetString("cmu-xeno-queen-ovi-bloom-cancel"), target, queen, PopupType.Medium);
            return;
        }

        TryCastClosingBloomLine(queen, anchor, target, ref args);
    }

    private void TryCastClosingBloomLine(
        Entity<CMUQueenOvipositorAbilityComponent> queen,
        EntityCoordinates anchor,
        EntityCoordinates target,
        ref CMUQueenClosingBloomActionEvent args)
    {
        var delta = target.Position - anchor.Position;
        if (Math.Abs(delta.X) > 0.5f && Math.Abs(delta.Y) > 0.5f)
        {
            _popup.PopupCoordinates(Loc.GetString("cmu-xeno-queen-ovi-bloom-alignment"), target, queen, PopupType.MediumCaution);
            return;
        }

        var hiveWeeds = OnSameHiveWeeds(queen, anchor) && OnHiveWeeds(anchor);
        var maxLength = hiveWeeds ? 7 : 5;
        var length = (int) MathF.Round(delta.Length());
        var secondIsAnchor = IsClosingBloomAnchor(queen, target);
        if (secondIsAnchor)
            length--;

        if (length < 1 || length > maxLength)
        {
            _popup.PopupCoordinates(Loc.GetString("cmu-xeno-queen-ovi-bloom-length", ("length", maxLength)), target, queen, PopupType.MediumCaution);
            return;
        }

        var axis = Math.Abs(delta.X) > Math.Abs(delta.Y)
            ? new Vector2(Math.Sign(delta.X), 0)
            : new Vector2(0, Math.Sign(delta.Y));
        var segments = new List<EntityCoordinates>(length);
        for (var i = 1; i <= length; i++)
        {
            var coordinates = new EntityCoordinates(anchor.EntityId, anchor.Position + axis * i);
            if (IsTileBlockedByImpassable(coordinates))
            {
                if (secondIsAnchor)
                {
                    _popup.PopupCoordinates(Loc.GetString("cmu-xeno-queen-ovi-bloom-blocked"), coordinates, queen, PopupType.MediumCaution);
                    return;
                }

                break;
            }

            segments.Add(coordinates);
        }

        if (segments.Count == 0)
        {
            _popup.PopupCoordinates(Loc.GetString("cmu-xeno-queen-ovi-bloom-blocked"), target, queen, PopupType.MediumCaution);
            return;
        }

        if (!_rmcActions.TryUseAction(args))
            return;

        args.Handled = true;
        ClearClosingBloomAnchor(queen);
        if (_net.IsClient)
            return;

        var lifetime = TimeSpan.FromSeconds(hiveWeeds ? 15 : 10);
        _audio.PlayPvs(new SoundCollectionSpecifier("RMCResinBuild"), anchor);
        for (var i = 0; i < segments.Count; i++)
        {
            var coordinates = segments[i];
            var delay = 2f + i * 0.1f;
            var marker = SpawnAtPosition("CMUQueenClosingBloomTileMarkerFx", coordinates);
            EnsureComp<TimedDespawnComponent>(marker).Lifetime = delay;

            var growthEntity = SpawnAtPosition(null, coordinates);
            var growth = EnsureComp<CMUQueenClosingBloomGrowthComponent>(growthEntity);
            growth.Queen = queen;
            growth.ResolvesAt = _timing.CurTime + TimeSpan.FromSeconds(delay);
            growth.Lifetime = lifetime;
            growth.MarkerFx = marker;
            Dirty(growthEntity, growth);
        }
    }

    private void OnReclamationPulse(Entity<CMUQueenOvipositorAbilityComponent> queen, ref CMUQueenReclamationPulseActionEvent args)
    {
        if (args.Handled || !IsQueenOvipositorValid(queen))
            return;

        var target = SnapToTileCenter(args.Target);
        if (IsTileBlockedByImpassable(target))
        {
            _popup.PopupCoordinates(Loc.GetString("cmu-xeno-queen-ovi-pulse-requirements"), target, queen, PopupType.MediumCaution);
            return;
        }

        var canCast = OnSameHiveWeeds(queen, target);
        if (!canCast)
        {
            _nearby.Clear();
            _lookup.GetEntitiesInRange(target, 8f, _nearby);
            canCast = _nearby.Any(ent => _hive.FromSameHive(queen.Owner, ent) &&
                                         ((HasComp<HiveLeaderComponent>(ent) && !_mobState.IsDead(ent)) ||
                                          HasComp<CMUQueenBroodAegisComponent>(ent)));
        }
        if (!canCast)
        {
            _popup.PopupCoordinates(Loc.GetString("cmu-xeno-queen-ovi-pulse-requirements"), target, queen, PopupType.MediumCaution);
            return;
        }

        if (!_rmcActions.TryUseAction(args))
            return;

        args.Handled = true;
        if (_net.IsClient)
            return;

        var hiveWeeds = OnSameHiveWeeds(queen, target) && OnHiveWeeds(target);
        var tileRadius = hiveWeeds ? ReclamationPulseHiveRadius : ReclamationPulseRegularRadius;
        var duration = hiveWeeds ? ReclamationPulseHiveDuration : ReclamationPulseDuration;
        var totalLifetime = (float) (ReclamationPulseTelegraphDuration + duration).TotalSeconds;

        var zoneEntity = SpawnAtPosition(null, target);
        var zone = EnsureComp<CMUQueenReclamationPulseZoneComponent>(zoneEntity);
        zone.Queen = queen;
        zone.Radius = tileRadius;
        zone.IsHiveWeeds = hiveWeeds;
        zone.ActivatesAt = _timing.CurTime + ReclamationPulseTelegraphDuration;
        zone.ExpiresAt = zone.ActivatesAt + duration;
        PopulateReclamationPulseTiles(queen, target, tileRadius, totalLifetime, zone);
        Dirty(zoneEntity, zone);

        _audio.PlayPvs(new SoundCollectionSpecifier("RMCResinBuild"), target);
        _popup.PopupCoordinates(Loc.GetString("cmu-xeno-queen-ovi-pulse-cast"), target, queen, PopupType.Large);
    }

    private void OnBroodAegis(Entity<CMUQueenOvipositorAbilityComponent> queen, ref CMUQueenBroodAegisActionEvent args)
    {
        if (args.Handled || !IsQueenOvipositorValid(queen))
            return;

        var target = SnapToTileCenter(args.Target);

        // Clicking an existing friendly Brood Aegis dissolves it for free (no plasma or cooldown).
        if (FindFriendlyAegisAt(queen, target) is { } existingNode &&
            HasComp<CMUQueenBroodAegisComponent>(existingNode))
        {
            _popup.PopupCoordinates(Loc.GetString("cmu-xeno-queen-ovi-aegis-dissolved"), target, queen, PopupType.Medium);
            if (!_net.IsClient)
                QueueDel(existingNode);
            return;
        }

        if (CountTotalAegisSlots(queen) >= AegisMaxNodes)
        {
            _popup.PopupEntity(Loc.GetString("cmu-xeno-queen-ovi-aegis-limit"), queen, queen);
            return;
        }

        if (!OnSameHiveWeeds(queen, target) || IsTileBlockedByImpassable(target))
        {
            _popup.PopupCoordinates(Loc.GetString("cmu-xeno-queen-ovi-aegis-weeds"), target, queen, PopupType.MediumCaution);
            return;
        }

        if (HasPendingAegisAt(target))
            return;

        if (!_plasma.TryRemovePlasmaPopup(queen.Owner, AegisPlasmaCost, popupOn: target))
            return;

        if (!_rmcActions.TryUseAction(args))
            return;

        args.Handled = true;
        if (_net.IsClient)
            return;

        var fx = SpawnAtPosition("CMUQueenBroodAegisFx", target);
        EnsureComp<TimedDespawnComponent>(fx).Lifetime = (float) AegisBuildTelegraphDuration.TotalSeconds;

        var growthEntity = SpawnAtPosition(null, target);
        _hive.SetSameHive(queen.Owner, growthEntity);
        var growth = EnsureComp<CMUQueenBroodAegisGrowthComponent>(growthEntity);
        growth.Queen = queen;
        growth.ResolvesAt = _timing.CurTime + AegisBuildTelegraphDuration;
        growth.TelegraphFx = fx;
        Dirty(growthEntity, growth);

        _audio.PlayPvs(new SoundCollectionSpecifier("RMCResinBuild"), target);
        _popup.PopupCoordinates(Loc.GetString("cmu-xeno-queen-ovi-aegis-growing"), target, queen, PopupType.Medium);
    }

    private void SpawnBroodAegisNode(EntityUid queen, EntityCoordinates target)
    {
        var placedNode = SpawnAtPosition("CMUQueenBroodAegis", target);
        _hive.SetSameHive(queen, placedNode);

        var onHiveWeeds = OnHiveWeeds(target);
        if (TryComp<XenoPheromonesComponent>(placedNode, out var phero))
        {
            _pheromones.SetPheromonesRangeAndMultiplier(
                (placedNode, phero),
                onHiveWeeds ? AegisHivePheromoneRange : AegisRegularPheromoneRange,
                FixedPoint2.New(onHiveWeeds ? AegisHivePheromoneStrength : AegisRegularPheromoneStrength));
        }

        var pheroObject = EnsureComp<XenoPheromonesObjectComponent>(placedNode);
        XenoActivePheromonesComponent? active = null;
        var activeNow = IsQueenOvipositorValid(queen) && TryComp(queen, out active);
        if (activeNow && active != null)
        {
            pheroObject.Pheromones = active.Pheromones;
            Dirty(placedNode, pheroObject);
            _pheromones.TryActivatePheromonesObject((placedNode, pheroObject));
        }

        _appearance.SetData(placedNode, CMUQueenBroodAegisVisuals.Active, activeNow);

        var aegis = EnsureComp<CMUQueenBroodAegisComponent>(placedNode);
        aegis.Queen = queen;
        aegis.NextWeedRegrowth = _timing.CurTime + AegisWeedRegrowthInterval;
        Dirty(placedNode, aegis);

        _audio.PlayPvs(new SoundCollectionSpecifier("RMCResinBuild"), target);
        _popup.PopupCoordinates(Loc.GetString("cmu-xeno-queen-ovi-aegis-placed"), target, queen, PopupType.Large);
    }

    private void OnBroodAegisExamined(Entity<CMUQueenBroodAegisComponent> ent, ref ExaminedEvent args)
    {
        if (!HasComp<XenoComponent>(args.Examiner))
            return;

        if (TryComp<XenoActivePheromonesComponent>(ent, out var active))
            args.PushMarkup(Loc.GetString("cmu-xeno-queen-ovi-aegis-examine-active", ("pheromone", active.Pheromones.ToString())));
        else
            args.PushMarkup(Loc.GetString("cmu-xeno-queen-ovi-aegis-examine-idle"));
    }

    private void OnLatticeExamined(Entity<CMUQueenResinLatticeComponent> ent, ref ExaminedEvent args)
    {
        if (!HasComp<XenoComponent>(args.Examiner))
            return;

        args.PushMarkup(Loc.GetString("cmu-xeno-queen-ovi-bloom-examine-xeno"));
    }

    private void OnPulsePullSlowdown(Entity<CMUQueenReclamationPulseComponent> ent, ref PullSlowdownAttemptEvent args)
    {
        args.SlowdownReduction = MathF.Max(args.SlowdownReduction, ent.Comp.SlowdownReduction);
    }

    private void OnPulseRemoved(Entity<CMUQueenReclamationPulseComponent> ent, ref ComponentRemove args)
    {
        _movement.RefreshMovementSpeedModifiers(ent.Owner);

        if (_net.IsServer && !TerminatingOrDeleted(ent.Owner) && !_mobState.IsDead(ent.Owner))
            _popup.PopupEntity(Loc.GetString("cmu-xeno-queen-ovi-pulse-wearoff"), ent.Owner, ent.Owner, PopupType.Small);
    }

    private void OnRippleSlowSpeed(Entity<CMUQueenRippleSlowComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        args.ModifySpeed(0.75f, 0.75f);
    }

    private void OnRippleSlowRemoved(Entity<CMUQueenRippleSlowComponent> ent, ref ComponentRemove args)
    {
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void UpdateAegisAuraBuffs()
    {
        _aegisRecoveryTargets.Clear();
        _aegisAuraTargets.Clear();
        _aegisPassiveRegenTargets.Clear();
        _aegisBestAura.Clear();

        // Pass 1: Active pheromone Brood Aegis nodes (prefer hive-weed node if overlapping).
        var activeNodes = EntityQueryEnumerator<CMUQueenBroodAegisComponent, XenoActivePheromonesComponent, XenoPheromonesComponent, XenoPheromonesObjectComponent>();
        while (activeNodes.MoveNext(out var node, out _, out var active, out var pheromones, out _))
        {
            var isHive = OnHiveWeeds(node.ToCoordinates());
            _nearby.Clear();
            _lookup.GetEntitiesInRange(node.ToCoordinates(), pheromones.PheromonesRange, _nearby);
            foreach (var target in _nearby)
            {
                if (!HasComp<XenoComponent>(target) || _mobState.IsDead(target) || !_hive.FromSameHive(node, target))
                    continue;

                if (_aegisBestAura.TryGetValue(target, out var existing))
                {
                    if (!existing.IsHive && isHive)
                        _aegisBestAura[target] = (active.Pheromones, true);
                }
                else
                {
                    _aegisBestAura[target] = (active.Pheromones, isHive);
                }
            }
        }

        foreach (var (target, info) in _aegisBestAura)
        {
            var hadAura = HasComp<CMUQueenBroodAegisAuraComponent>(target);
            var aura = EnsureComp<CMUQueenBroodAegisAuraComponent>(target);
            if (!hadAura || aura.Pheromones != info.Pheromones || aura.IsHiveWeeds != info.IsHive)
            {
                aura.Pheromones = info.Pheromones;
                aura.IsHiveWeeds = info.IsHive;
                Dirty(target, aura);
                _armor.UpdateArmorValue(target);
            }

            _aegisAuraTargets.Add(target);

            if (info.Pheromones == XenoPheromones.Warding && _flammable.IsOnFire(target))
            {
                _flammable.Pat(target, -AegisWardingExtinguishStacksPerSecond);
            }

            if (info.Pheromones == XenoPheromones.Recovery)
            {
                if (TryComp<XenoPlasmaComponent>(target, out var plasma))
                {
                    var plasmaRate = info.IsHive ? AegisHivePlasmaRegenFraction : AegisRegularPlasmaRegenFraction;
                    _plasma.RegenPlasma((target, plasma), plasma.MaxPlasma * plasmaRate);
                }

                if (TryComp<XenoRegenComponent>(target, out var regen))
                {
                    if (!HasComp<CMUQueenBroodAegisRecoveryBuffComponent>(target))
                    {
                        var buff = EnsureComp<CMUQueenBroodAegisRecoveryBuffComponent>(target);
                        buff.PreviousHealOffWeeds = regen.HealOffWeeds;
                        Dirty(target, buff);
                    }

                    _xeno.SetHealOffWeeds((target, regen), true);
                    _aegisRecoveryTargets.Add(target);
                }
            }
        }

        // Pass 2: Idle Brood Aegis nodes (no active pheromones) grant nearby hive xenos slow health & plasma regen.
        var allNodes = EntityQueryEnumerator<CMUQueenBroodAegisComponent, XenoPheromonesComponent>();
        while (allNodes.MoveNext(out var node, out _, out var pheromones))
        {
            if (HasComp<XenoActivePheromonesComponent>(node))
                continue;

            var isHive = OnHiveWeeds(node.ToCoordinates());
            _nearby.Clear();
            _lookup.GetEntitiesInRange(node.ToCoordinates(), pheromones.PheromonesRange, _nearby);
            foreach (var target in _nearby)
            {
                if (!HasComp<XenoComponent>(target) || _mobState.IsDead(target) || !_hive.FromSameHive(node, target))
                    continue;

                if (_aegisAuraTargets.Contains(target) || !_aegisPassiveRegenTargets.Add(target))
                    continue;

                if (TryComp<XenoPlasmaComponent>(target, out var plasma))
                {
                    var plasmaRate = (isHive ? AegisHivePlasmaRegenFraction : AegisRegularPlasmaRegenFraction) * AegisIdlePlasmaMultiplier;
                    _plasma.RegenPlasma((target, plasma), plasma.MaxPlasma * plasmaRate);
                }

                if (!_flammable.IsOnFire(target) &&
                    TryComp<MobThresholdsComponent>(target, out var thresholds) &&
                    _mobThresholds.TryGetIncapThreshold(target, out var threshold, thresholds))
                {
                    var healAmount = threshold.Value / 65 * AegisIdleHealthMultiplier;
                    if (healAmount > FixedPoint2.Zero)
                        _xeno.HealDamage(target, healAmount);
                }
            }
        }

        var buffs = EntityQueryEnumerator<CMUQueenBroodAegisRecoveryBuffComponent>();
        while (buffs.MoveNext(out var target, out _))
        {
            if (!_aegisRecoveryTargets.Contains(target))
                RemComp<CMUQueenBroodAegisRecoveryBuffComponent>(target);
        }

        var auraTargets = EntityQueryEnumerator<CMUQueenBroodAegisAuraComponent>();
        while (auraTargets.MoveNext(out var target, out _))
        {
            if (!_aegisAuraTargets.Contains(target))
                RemComp<CMUQueenBroodAegisAuraComponent>(target);
        }
    }

    private void OnAegisRecoveryBuffRemoved(Entity<CMUQueenBroodAegisRecoveryBuffComponent> ent, ref ComponentRemove args)
    {
        if (TryComp<XenoRegenComponent>(ent, out var regen))
            _xeno.SetHealOffWeeds((ent.Owner, regen), ent.Comp.PreviousHealOffWeeds);
    }

    private void OnAegisAuraRemoved(Entity<CMUQueenBroodAegisAuraComponent> ent, ref ComponentRemove args)
    {
        _armor.UpdateArmorValue(ent.Owner);
    }

    private void OnAegisGetArmor(Entity<CMUQueenBroodAegisAuraComponent> ent, ref CMGetArmorEvent args)
    {
        // CMU14 balance: Crushers (and strains), Queens, Hedgehog Ravagers, and Valkyrie Praetorians do not receive the Brood Aegis Warding armor bonus.
        if (ent.Comp.Pheromones != XenoPheromones.Warding ||
            IsCrusher(ent.Owner) ||
            IsQueen(ent.Owner) ||
            IsHedgehogRavager(ent.Owner) ||
            IsValkyriePraetorian(ent.Owner))
            return;

        // CMU14 balance: Defenders (and strains) and Despoilers receive a flat +5 Brood Aegis Warding armor bonus on normal or hive weeds.
        if (IsDefender(ent.Owner) || IsDespoiler(ent.Owner))
        {
            args.XenoArmor += AegisWardingCappedArmorBonus;
            return;
        }

        args.XenoArmor += ent.Comp.IsHiveWeeds ? AegisWardingHiveArmorBonus : AegisWardingArmorBonus;
    }

    private void OnAegisGetMeleeDamage(Entity<CMUQueenBroodAegisAuraComponent> ent, ref GetMeleeDamageEvent args)
    {
        if (ent.Comp.Pheromones != XenoPheromones.Frenzy)
            return;

        args.Damage *= ent.Comp.IsHiveWeeds ? AegisFrenzyHiveDamageMultiplier : AegisFrenzyDamageMultiplier;
    }

    private void OnAegisGetTackle(Entity<CMUQueenBroodAegisAuraComponent> ent, ref RMCGetTackleEvent args)
    {
        // CMU14 balance: Carriers (and Eggsac Carriers) keep their normal tackle attempts under Frenzy Brood Aegis.
        if (ent.Comp.Pheromones != XenoPheromones.Frenzy || IsCarrier(ent.Owner))
            return;

        args.Max = Math.Max(args.Min, args.Max - AegisFrenzyMaxTackleReduction);
    }

    private bool IsCrusher(EntityUid uid)
    {
        return TryComp<XenoComponent>(uid, out var xeno) && xeno.Role == CrusherRoleId;
    }

    private bool IsDefender(EntityUid uid)
    {
        return TryComp<XenoComponent>(uid, out var xeno) && xeno.Role == DefenderRoleId;
    }

    private bool IsDespoiler(EntityUid uid)
    {
        return TryComp<XenoComponent>(uid, out var xeno) && xeno.Role == DespoilerRoleId;
    }

    private bool IsQueen(EntityUid uid)
    {
        return TryComp<XenoComponent>(uid, out var xeno) && xeno.Role == QueenRoleId;
    }

    private bool IsHedgehogRavager(EntityUid uid)
    {
        return Prototype(uid)?.ID == HedgehogRavagerPrototypeId;
    }

    private bool IsValkyriePraetorian(EntityUid uid)
    {
        return Prototype(uid)?.ID == ValkyriePraetorianPrototypeId;
    }

    private bool IsCarrier(EntityUid uid)
    {
        return TryComp<XenoComponent>(uid, out var xeno) && xeno.Role == CarrierRoleId;
    }

    private bool OnSameHiveWeeds(EntityUid queen, EntityCoordinates coordinates)
    {
        if (_transform.GetGrid(coordinates) is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return false;

        var weeds = _weeds.GetWeedsOnFloor((gridUid, grid), coordinates);
        return weeds != null && _hive.FromSameHive(queen, weeds.Value.Owner);
    }

    private bool OnHiveWeeds(EntityCoordinates coordinates)
    {
        if (_transform.GetGrid(coordinates) is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return false;

        return _weeds.IsOnHiveWeeds((gridUid, grid), coordinates);
    }

    private bool IsTileBlockedByImpassable(EntityCoordinates coordinates)
    {
        if (_transform.GetGrid(coordinates) is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return false;

        var indices = _map.CoordinatesToTile(gridUid, grid, coordinates);
        return _turf.IsTileBlocked(gridUid, indices, CollisionGroup.Impassable, grid);
    }

    private bool IsClosingBloomAnchor(EntityUid queen, EntityCoordinates coordinates)
    {
        // Weeded walls/windows count as anchors; plain open floor weeds do not.
        if (OnSameHiveWeeds(queen, coordinates) && IsTileBlockedByImpassable(coordinates))
            return true;

        // Keep the lookup strictly inside the target tile so adjacent full-tile resin walls do not bleed over.
        _nearby.Clear();
        _lookup.GetEntitiesInRange(coordinates, 0.35f, _nearby);
        return _nearby.Any(entity =>
            !HasComp<CMUQueenResinLatticeComponent>(entity) &&
            _hive.FromSameHive(queen, entity) &&
            (HasComp<XenoConstructionSupportComponent>(entity) || HasComp<XenoConstructComponent>(entity)));
    }

    private bool TryFindClosingBloomAutoRoute(
        EntityUid queen,
        EntityCoordinates target,
        out EntityCoordinates routeAnchor,
        out EntityCoordinates routeEnd)
    {
        routeAnchor = default;
        routeEnd = default;

        if (_transform.GetGrid(target) is not { } gridUid)
            return false;

        const int maxSearch = 8;

        // First: look for the shortest clear line between two anchors bracketing target on X or Y axis.
        var bestBracketDist = int.MaxValue;
        var foundBracket = false;
        foreach (var (dirA, dirB) in ClosingBloomAxes)
        {
            var anchorA = FindAnchorInDirection(queen, gridUid, target.Position, dirA, maxSearch);
            var anchorB = FindAnchorInDirection(queen, gridUid, target.Position, dirB, maxSearch);
            if (anchorA == null || anchorB == null)
                continue;

            var totalDist = (int) MathF.Round((anchorB.Value.Position - anchorA.Value.Position).Length());
            var pathLength = totalDist - 1;
            var maxLength = OnSameHiveWeeds(queen, anchorA.Value) && OnHiveWeeds(anchorA.Value) ? 7 : 5;
            if (pathLength < 1 || pathLength > maxLength || totalDist >= bestBracketDist)
                continue;

            if (!IsClosingBloomPathClear(anchorA.Value, anchorB.Value, endpointIsAnchor: true))
                continue;

            bestBracketDist = totalDist;
            routeAnchor = anchorA.Value;
            routeEnd = anchorB.Value;
            foundBracket = true;
        }

        if (foundBracket)
            return true;

        // Fallback: nearest single valid anchor in a cardinal direction with a clear path to target.
        for (var dist = 1; dist <= maxSearch; dist++)
        {
            foreach (var dir in CardinalOffsets)
            {
                var candidate = new EntityCoordinates(gridUid, target.Position + new Vector2(dir.X * dist, dir.Y * dist));
                if (!IsClosingBloomAnchor(queen, candidate))
                    continue;

                var maxLength = OnSameHiveWeeds(queen, candidate) && OnHiveWeeds(candidate) ? 7 : 5;
                if (dist > maxLength)
                    continue;

                if (!IsClosingBloomPathClear(candidate, target, endpointIsAnchor: false))
                    continue;

                routeAnchor = candidate;
                routeEnd = target;
                return true;
            }
        }

        return false;
    }

    private EntityCoordinates? FindAnchorInDirection(
        EntityUid queen,
        EntityUid gridUid,
        Vector2 originPos,
        Vector2i direction,
        int maxDistance)
    {
        for (var dist = 1; dist <= maxDistance; dist++)
        {
            var candidate = new EntityCoordinates(gridUid, originPos + new Vector2(direction.X * dist, direction.Y * dist));
            if (IsClosingBloomAnchor(queen, candidate))
                return candidate;

            if (IsTileBlockedByImpassable(candidate))
                return null;
        }

        return null;
    }

    private bool IsClosingBloomPathClear(EntityCoordinates origin, EntityCoordinates target, bool endpointIsAnchor)
    {
        var delta = target.Position - origin.Position;
        var steps = (int) MathF.Round(delta.Length());
        if (steps < 1)
            return false;

        var axis = Math.Abs(delta.X) > Math.Abs(delta.Y)
            ? new Vector2(Math.Sign(delta.X), 0)
            : new Vector2(0, Math.Sign(delta.Y));
        var checkSteps = endpointIsAnchor ? steps - 1 : steps;
        for (var i = 1; i <= checkSteps; i++)
        {
            var coords = new EntityCoordinates(origin.EntityId, origin.Position + axis * i);
            if (IsTileBlockedByImpassable(coords))
                return false;
        }

        return checkSteps >= 1;
    }

    private static void ClearClosingBloomAnchor(Entity<CMUQueenOvipositorAbilityComponent> queen)
    {
        queen.Comp.ClosingBloomAnchor = null;
        queen.Comp.ClosingBloomAnchorExpiresAt = TimeSpan.Zero;
    }

    private void PopulateReclamationPulseTiles(
        EntityUid queen,
        EntityCoordinates center,
        int tileRadius,
        float totalLifetime,
        CMUQueenReclamationPulseZoneComponent zone)
    {
        zone.TileCoordinates.Clear();
        zone.TileMarkers.Clear();

        if (_transform.GetGrid(center) is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
        {
            zone.TileCoordinates.Add(center);
            var marker = SpawnAtPosition("CMUQueenReclamationPulseTelegraphTile", center);
            EnsureComp<TimedDespawnComponent>(marker).Lifetime = totalLifetime;
            zone.TileMarkers.Add(marker);
            return;
        }

        var centerMap = _transform.ToMapCoordinates(center);
        for (var x = -tileRadius; x <= tileRadius; x++)
        {
            for (var y = -tileRadius; y <= tileRadius; y++)
            {
                var coordinates = new EntityCoordinates(gridUid, center.Position + new Vector2(x, y));
                var indices = _map.CoordinatesToTile(gridUid, grid, coordinates);
                if (_turf.IsTileBlocked(gridUid, indices, CollisionGroup.Impassable, grid))
                    continue;

                if ((x != 0 || y != 0) && IsRippleLineBlocked(centerMap, _transform.ToMapCoordinates(coordinates), queen))
                    continue;

                zone.TileCoordinates.Add(coordinates);
                var marker = SpawnAtPosition("CMUQueenReclamationPulseTelegraphTile", coordinates);
                EnsureComp<TimedDespawnComponent>(marker).Lifetime = totalLifetime;
                zone.TileMarkers.Add(marker);
            }
        }
    }

    private void ReleaseMapWideLeaderBursts(EntityUid queen, MapId mapId)
    {
        var leaders = EntityQueryEnumerator<HiveLeaderComponent, TransformComponent>();
        while (leaders.MoveNext(out var leader, out _, out var leaderXform))
        {
            if (leaderXform.MapID != mapId || _mobState.IsDead(leader) || !_hive.FromSameHive(queen, leader))
                continue;

            var leaderCoordinates = SnapToTileCenter(_transform.GetMoverCoordinates(leader));
            var hiveBurst = OnSameHiveWeeds(queen, leaderCoordinates) && OnHiveWeeds(leaderCoordinates);
            var burstRadius = hiveBurst ? ReclamationPulseHiveRadius : ReclamationPulseRegularRadius;
            var reduction = hiveBurst ? ReclamationHiveSlowdownReduction : ReclamationRegularSlowdownReduction;

            SpawnAtPosition("CMUQueenReclamationPulseRelayFx", leaderCoordinates);
            _aura.GiveAura(leader, ReclamationOutlineColor, TimeSpan.FromSeconds(1), outlineWidth: 1, flash: true, flashFrequency: 1, flashMinAlpha: 0.1f, flashMaxAlpha: 1f);
            _jitter.DoJitter(leader, TimeSpan.FromSeconds(1), true);
            ApplyReclamationPulse(queen, leaderCoordinates, burstRadius, ReclamationLeaderBurstDuration, reduction);
        }
    }

    private void ApplyReclamationPulse(EntityUid queen, EntityCoordinates origin, float radius, TimeSpan duration, float slowdownReduction)
    {
        var originMap = _transform.ToMapCoordinates(origin);
        _nearby.Clear();
        _lookup.GetEntitiesInRange(origin, radius * 1.5f + 0.5f, _nearby);
        foreach (var target in _nearby)
        {
            if (!HasComp<XenoComponent>(target) || _mobState.IsDead(target) || !_hive.FromSameHive(queen, target))
                continue;

            var targetCoords = SnapToTileCenter(_transform.GetMoverCoordinates(target));
            if (targetCoords.EntityId != origin.EntityId)
                continue;

            var delta = targetCoords.Position - origin.Position;
            var tileDist = Math.Max(Math.Abs((int) MathF.Round(delta.X)), Math.Abs((int) MathF.Round(delta.Y)));
            if (tileDist > radius)
                continue;

            if (IsRippleLineBlocked(originMap, _transform.GetMapCoordinates(target), queen))
                continue;

            ApplyReclamationBuff(target, duration, slowdownReduction);
        }
    }

    private void ApplyReclamationBuff(EntityUid target, TimeSpan duration, float slowdownReduction)
    {
        var hadPulse = HasComp<CMUQueenReclamationPulseComponent>(target);
        var pulse = EnsureComp<CMUQueenReclamationPulseComponent>(target);
        var targetExpiry = _timing.CurTime + duration;
        var changed = !hadPulse;

        if (pulse.ExpiresAt < targetExpiry)
        {
            pulse.ExpiresAt = targetExpiry;
            changed = true;
        }

        if (pulse.SlowdownReduction < slowdownReduction)
        {
            pulse.SlowdownReduction = slowdownReduction;
            changed = true;
        }

        if (changed)
        {
            Dirty(target, pulse);
            _movement.RefreshMovementSpeedModifiers(target);
        }

        var notice = EnsureComp<CMUQueenReclamationNoticeCooldownComponent>(target);
        if (_timing.CurTime >= notice.NextNoticeAt)
        {
            notice.NextNoticeAt = _timing.CurTime + ReclamationNoticeCooldown;
            _popup.PopupEntity(Loc.GetString("cmu-xeno-queen-ovi-pulse-start"), target, target, PopupType.Small);
        }
    }

    private void PopulateWeedRippleTiles(
        EntityUid queen,
        EntityCoordinates center,
        int tileRadius,
        CMUQueenWeedRippleTelegraphComponent component)
    {
        component.AffectedTiles.Clear();
        component.BoundWeeds.Clear();
        if (_transform.GetGrid(center) is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return;

        component.CenterTile = _map.CoordinatesToTile(gridUid, grid, center);
        var gridEnt = new Entity<MapGridComponent>(gridUid, grid);
        var centerMap = _transform.ToMapCoordinates(center);
        for (var x = -tileRadius; x <= tileRadius; x++)
        {
            for (var y = -tileRadius; y <= tileRadius; y++)
            {
                var coordinates = new EntityCoordinates(gridUid, center.Position + new Vector2(x, y));
                var weeds = _weeds.GetWeedsOnFloor(gridEnt, coordinates);
                if (weeds == null || !_hive.FromSameHive(queen, weeds.Value.Owner))
                    continue;

                var dist = Math.Max(Math.Abs(x), Math.Abs(y));
                if (dist > WeedRippleRegularRadius && !HasComp<HiveWeedsComponent>(weeds.Value.Owner))
                    continue;

                if (dist > 0 && IsRippleLineBlocked(centerMap, _transform.ToMapCoordinates(coordinates), queen))
                    continue;

                var tile = component.CenterTile + new Vector2i(x, y);
                component.AffectedTiles.Add(tile);
                component.BoundWeeds[tile] = weeds.Value.Owner;
            }
        }
    }

    private bool PruneClearedRippleTiles(EntityUid uid, CMUQueenWeedRippleTelegraphComponent ripple)
    {
        var changed = false;
        for (var i = ripple.AffectedTiles.Count - 1; i >= 0; i--)
        {
            var tile = ripple.AffectedTiles[i];
            if (ripple.BoundWeeds.TryGetValue(tile, out var boundWeed) &&
                Exists(boundWeed) &&
                !TerminatingOrDeleted(boundWeed) &&
                _hive.FromSameHive(ripple.Queen, boundWeed))
            {
                continue;
            }

            ripple.AffectedTiles.RemoveAt(i);
            ripple.BoundWeeds.Remove(tile);
            changed = true;
        }

        if (changed)
            Dirty(uid, ripple);

        return ripple.AffectedTiles.Count > 0;
    }

    private bool IsQueenOvipositorValid(EntityUid queen)
    {
        return Exists(queen) &&
               HasComp<XenoAttachedOvipositorComponent>(queen) &&
               !_mobState.IsDead(queen);
    }

    private bool IsRippleLineBlocked(MapCoordinates origin, MapCoordinates target, EntityUid ignore)
    {
        if (origin.MapId != target.MapId)
            return true;

        var diff = target.Position - origin.Position;
        var distance = diff.Length();
        if (distance < 0.1f)
            return false;

        var ray = new CollisionRay(origin.Position, diff.Normalized(), (int) CollisionGroup.Impassable);
        foreach (var _ in _physics.IntersectRay(origin.MapId, ray, distance, ignore, returnOnFirstHit: true))
        {
            return true;
        }

        return false;
    }

    private EntityCoordinates SnapToTileCenter(EntityCoordinates coordinates)
    {
        if (_transform.GetGrid(coordinates) is not { } gridUid)
            return coordinates;

        var gridCoords = _transform.WithEntityId(coordinates, gridUid);
        return new EntityCoordinates(gridUid, gridCoords.Position.Floored() + Vector2.One / 2);
    }

    private EntityUid? FindFriendlyAegisAt(EntityUid queen, EntityCoordinates coordinates)
    {
        _nearby.Clear();
        _lookup.GetEntitiesInRange(coordinates, 0.5f, _nearby);
        foreach (var ent in _nearby)
        {
            if (HasComp<CMUQueenBroodAegisComponent>(ent) && _hive.FromSameHive(queen, ent))
                return ent;
        }

        return null;
    }

    private bool HasPendingAegisAt(EntityCoordinates coordinates)
    {
        _nearby.Clear();
        _lookup.GetEntitiesInRange(coordinates, 0.5f, _nearby);
        return _nearby.Any(HasComp<CMUQueenBroodAegisGrowthComponent>);
    }

    private int CountExistingAegisNodes(EntityUid queen)
    {
        var count = 0;
        var nodes = EntityQueryEnumerator<CMUQueenBroodAegisComponent>();
        while (nodes.MoveNext(out var existingNode, out _))
        {
            if (_hive.FromSameHive(queen, existingNode))
                count++;
        }

        return count;
    }

    private int CountTotalAegisSlots(EntityUid queen)
    {
        var count = CountExistingAegisNodes(queen);
        var pending = EntityQueryEnumerator<CMUQueenBroodAegisGrowthComponent>();
        while (pending.MoveNext(out var growthEntity, out _))
        {
            if (_hive.FromSameHive(queen, growthEntity))
                count++;
        }

        return count;
    }

    private void RegrowNearbyWeeds(EntityUid node, CMUQueenBroodAegisComponent aegis)
    {
        if (aegis.Queen is not { } queen || !Exists(queen))
            return;

        var nodeCoordinates = _transform.GetMoverCoordinates(node);
        if (_transform.GetGrid(nodeCoordinates) is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var gridComp))
            return;

        var grid = new Entity<MapGridComponent>(gridUid, gridComp);
        var center = nodeCoordinates.Position.Floored() + Vector2.One / 2;
        var maxSq = AegisWeedRegrowthRadius * AegisWeedRegrowthRadius;
        var regrown = 0;
        var attempts = 0;
        for (var x = -AegisWeedRegrowthRadius; x <= AegisWeedRegrowthRadius && regrown < 6 && attempts < 14; x++)
        {
            for (var y = -AegisWeedRegrowthRadius; y <= AegisWeedRegrowthRadius && regrown < 6 && attempts < 14; y++)
            {
                if (x * x + y * y > maxSq)
                    continue;

                var coordinates = new EntityCoordinates(gridUid, center + new Vector2(x, y));
                if (_weeds.GetWeedsOnFloor(grid, coordinates) != null || !_weeds.HasWeedsNearby(grid, coordinates, 5))
                    continue;

                attempts++;
                if (!_weeds.CanPlaceWeedsPopup(queen, grid, coordinates, true))
                    continue;

                var weed = SpawnAtPosition("XenoHiveWeeds", coordinates);
                _hive.SetSameHive(queen, weed);
                regrown++;
            }
        }
    }

    private void OnLatticePreventCollide(Entity<CMUQueenResinLatticeComponent> ent, ref PreventCollideEvent args)
    {
        if (HasComp<XenoComponent>(args.OtherEntity) ||
            HasComp<KnockedDownComponent>(args.OtherEntity) ||
            _standing.IsDown(args.OtherEntity))
        {
            args.Cancelled = true;
        }
    }
}
