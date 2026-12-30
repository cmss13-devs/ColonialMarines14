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
using Content.Shared._RMC14.Tether;
using Content.Shared._RMC14.Vehicle;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Abduct;
using Content.Shared._RMC14.Xenonids.Construction;
using Content.Shared._RMC14.Xenonids.Construction.Nest;
using Content.Shared._RMC14.Xenonids.Egg;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.HiveLeader;
using Content.Shared._RMC14.Xenonids.Hook;
using Content.Shared._RMC14.Xenonids.Pheromones;
using Content.Shared._RMC14.Xenonids.Plasma;
using Content.Shared._RMC14.Xenonids.Projectile;
using Content.Shared._RMC14.Xenonids.TailSeize;
using Content.Shared._RMC14.Xenonids.Weeds;
using Content.Shared.Actions;
using Content.Shared.Buckle.Components;
using Content.Shared.CMU14.Blackfoot;
using Content.Shared.CMU14.Yautja;
using Content.Shared.Coordinates;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.GameTicking;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Jittering;
using Content.Shared.Maps;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Events;
using Content.Shared.Movement.Systems;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameStates;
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
    private const string BullRoleId = "CMXenoBull";
    private const string BurrowerRoleId = "CMXenoBurrower";
    private const string RavagerRoleId = "CMXenoRavager";
    private const string QueenRoleId = "CMXenoQueen";
    private const string CarrierRoleId = "CMXenoCarrier";
    private const string HivelordRoleId = "CMXenoHivelord";
    private const string WarriorRoleId = "CMXenoWarrior";
    private const string HedgehogRavagerPrototypeId = "RMCXenoRavagerHedgehog";
    private const string PraetorianPrototypeId = "CMXenoPraetorian";
    private const string OppressorPraetorianPrototypeId = "RMCXenoPraetorianOppressor";
    private const string ValkyriePraetorianPrototypeId = "RMCXenoPraetorianValkyrie";
    private const string VanguardPraetorianPrototypeId = "RMCXenoPraetorianVanguard";
    private const string VenatorSpitterPrototypeId = "CMXenoSpitterVenator";
    private const string VenatorSpitterHivelessPrototypeId = "CMUXenoSpitterVenatorHL";

    private static readonly SoundSpecifier WeedRippleCastSound = new SoundCollectionSpecifier("RMCResinBuild");
    private static readonly SoundSpecifier WeedRippleImpactSound = new SoundPathSpecifier("/Audio/CMU14/Xeno/alien_weed_ripple.ogg");
    private static readonly TimeSpan WeedRippleTelegraphDuration = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan WeedRipplePreSnareWindow = TimeSpan.FromSeconds(0.75);
    private static readonly TimeSpan WeedRippleActiveDuration = TimeSpan.FromSeconds(0.2);
    private static readonly TimeSpan WeedRippleShockwaveDuration = TimeSpan.FromSeconds(0.45);
    private static readonly TimeSpan WeedRippleLingeringDuration = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan WeedRippleHiveLingeringDuration = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan WeedRippleZoneSlowRefreshDuration = TimeSpan.FromSeconds(0.25);
    private static readonly TimeSpan WeedRippleKnockdownDuration = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan WeedRippleHiveKnockdownDuration = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan WeedRippleCenterKnockdownBonus = TimeSpan.FromSeconds(0.25);
    private static readonly TimeSpan WeedRippleDazeDuration = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan WeedRippleHiveDazeDuration = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan WeedRippleSlowDuration = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan WeedRippleHiveSlowDuration = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan WeedRippleXenoSurgeDuration = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan WeedRippleHiveXenoSurgeDuration = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan WeedRippleImmunityDuration = TimeSpan.FromSeconds(4);

    private const int WeedRippleRegularRadius = 2;
    private const int WeedRippleHiveRadius = 3;
    private const float WeedRipplePreSnareSpeedMultiplier = 0.85f;
    private const float WeedRippleLingeringSpeedMultiplier = 0.75f;
    private const float WeedRippleHitSpeedMultiplier = 0.60f;
    private const float WeedRippleHiveHitSpeedMultiplier = 0.55f;
    private const float WeedRipplePullDistance = 1.25f;
    private const float WeedRippleHivePullDistance = 1.5f;
    private const float WeedRippleMinPullDistance = 0.25f;
    private const float WeedRippleXenoSurgeSpeedMultiplier = 1.15f;
    private const int WeedRippleXenoSurgeHeal = 20;
    private const int WeedRippleHiveXenoSurgeHeal = 35;

    private const int ReclamationPulseRegularRadius = 4;
    private const int ReclamationPulseHiveRadius = 5;
    private const float ReclamationRegularSlowdownReduction = 0.75f;
    private const float ReclamationHiveSlowdownReduction = 1.0f;
    private const float ReclamationBaseSpeedMultiplier = 1.08f;
    private const float ReclamationPullingSpeedMultiplier = 1.10f;
    private const int ReclamationRegularPullArmorBonus = 10;
    private const int ReclamationHivePullArmorBonus = 15;
    private const int ReclamationRegularPullHealPerSecond = 12;
    private const int ReclamationHivePullHealPerSecond = 16;
    private const float ReclamationAegisDeliveryHealthRatioThreshold = 0.40f;
    private const int ReclamationAegisDeliveryBurstHeal = 45;
    private const int ReclamationAegisDeliveryRescuerPlasma = 50;
    private static readonly TimeSpan ReclamationAegisDeliveryQueenCooldownRefund = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ReclamationAegisDeliveryTargetCooldown = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ReclamationBloomDeliveryCarryBonus = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ReclamationBloomDeliveryQueenCooldownRefund = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ReclamationPullAuraDuration = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan ReclamationPulseTelegraphDuration = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan ReclamationPulseDuration = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ReclamationPulseHiveDuration = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan ReclamationRegularCarryDuration = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ReclamationHiveCarryDuration = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ReclamationLeaderBurstDuration = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan ReclamationHiveLeaderBurstDuration = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ReclamationPullHealInterval = TimeSpan.FromSeconds(1);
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
    private static readonly TimeSpan AegisBuildTelegraphDuration = TimeSpan.FromSeconds(6);

    private const int ClosingBloomRegularMaxLength = 5;
    private const int ClosingBloomHiveMaxLength = 7;
    private const float ClosingBloomBaseDelaySeconds = 0.9f;
    private const float ClosingBloomStepDelaySeconds = 0.05f;
    private static readonly TimeSpan ClosingBloomRegularLifetime = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ClosingBloomHiveLifetime = TimeSpan.FromSeconds(22);
    private static readonly TimeSpan ClosingBloomSnagDuration = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan ClosingBloomSnagDazeDuration = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ClosingBloomSnagTriggerCooldown = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan ClosingBloomSnagOppressorCooldownRefund = TimeSpan.FromSeconds(2);
    private const float ClosingBloomSnagSpeedMultiplier = 0.55f;
    private const float ClosingBloomOppressorBuffRange = 2.5f;
    private static readonly TimeSpan ClosingBloomOppressorBuffDuration = TimeSpan.FromSeconds(1.5);
    private const float ClosingBloomOppressorBuffSpeedMultiplier = 1.10f;
    private static readonly TimeSpan ClosingBloomOppressorBuffUpdateInterval = TimeSpan.FromSeconds(0.25);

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

    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private CMArmorSystem _armor = default!;
    [Dependency] private SharedAuraSystem _aura = default!;
    [Dependency] private RMCCameraShakeSystem _cameraShake = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private RMCDazedSystem _dazed = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedRMCFlammableSystem _flammable = default!;
    [Dependency] private SharedGunSystem _gun = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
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
    private readonly List<(EntityUid Lattice, EntityUid Target, EntityUid Hooker)> _pendingBloomSnags = new();
    private readonly List<(EntityUid Lattice, EntityUid Victim, EntityUid Puller)> _pendingBloomReclaimDeliveries = new();
    private readonly HashSet<uint> _aegisDeliveredCasts = new();
    private readonly HashSet<uint> _bloomDeliveredCasts = new();
    private uint _nextReclamationCastId = 1;
    private TimeSpan _nextAegisBuffUpdate;
    private TimeSpan _nextBloomOppressorBuffUpdate;

    public override void Initialize()
    {
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestartCleanup);
        SubscribeLocalEvent<CMUQueenOvipositorAbilityComponent, CMUQueenWeedRippleActionEvent>(OnWeedRipple);
        SubscribeLocalEvent<CMUQueenOvipositorAbilityComponent, CMUQueenClosingBloomActionEvent>(OnClosingBloom);
        SubscribeLocalEvent<CMUQueenOvipositorAbilityComponent, CMUQueenReclamationPulseActionEvent>(OnReclamationPulse);
        SubscribeLocalEvent<CMUQueenOvipositorAbilityComponent, CMUQueenBroodAegisActionEvent>(OnBroodAegis);
        SubscribeLocalEvent<CMUQueenReclamationPulseComponent, PullSlowdownAttemptEvent>(OnPulsePullSlowdown);
        SubscribeLocalEvent<CMUQueenReclamationPulseComponent, RefreshMovementSpeedModifiersEvent>(OnPulseMovementSpeed);
        SubscribeLocalEvent<CMUQueenReclamationPulseComponent, CMGetArmorEvent>(OnPulseGetArmor);
        SubscribeLocalEvent<CMUQueenReclamationPulseComponent, PreventCollideEvent>(OnPulsePullerPreventCollide);
        SubscribeLocalEvent<CMUQueenReclamationPulseComponent, ComponentStartup>(OnPulseStartup);
        SubscribeLocalEvent<CMUQueenReclamationPulseComponent, AfterAutoHandleStateEvent>(OnPulseStateHandled);
        SubscribeLocalEvent<CMUQueenReclamationPulseComponent, PullStartedMessage>(OnPulsePullStarted);
        SubscribeLocalEvent<CMUQueenReclamationPulseComponent, PullStoppedMessage>(OnPulsePullStopped);
        SubscribeLocalEvent<CMUQueenReclamationPulseComponent, ComponentRemove>(OnPulseRemoved);
        SubscribeLocalEvent<CMUQueenReclamationPulledComponent, PreventCollideEvent>(OnPulsePulledPreventCollide);
        SubscribeLocalEvent<CMUQueenRippleSlowComponent, RefreshMovementSpeedModifiersEvent>(OnRippleSlowSpeed);
        SubscribeLocalEvent<CMUQueenRippleSlowComponent, ComponentStartup>(OnRippleSlowStartup);
        SubscribeLocalEvent<CMUQueenRippleSlowComponent, AfterAutoHandleStateEvent>(OnRippleSlowStateHandled);
        SubscribeLocalEvent<CMUQueenRippleSlowComponent, ComponentRemove>(OnRippleSlowRemoved);
        SubscribeLocalEvent<CMUQueenRippleXenoSurgeComponent, RefreshMovementSpeedModifiersEvent>(OnRippleXenoSurgeSpeed);
        SubscribeLocalEvent<CMUQueenRippleXenoSurgeComponent, ComponentStartup>(OnRippleXenoSurgeStartup);
        SubscribeLocalEvent<CMUQueenRippleXenoSurgeComponent, AfterAutoHandleStateEvent>(OnRippleXenoSurgeStateHandled);
        SubscribeLocalEvent<CMUQueenRippleXenoSurgeComponent, ComponentRemove>(OnRippleXenoSurgeRemoved);
        SubscribeLocalEvent<CMUQueenRippleScatterComponent, GunRefreshModifiersEvent>(OnRippleScatterRefresh);
        SubscribeLocalEvent<CMUQueenRippleDisorientComponent, ComponentStartup>(OnRippleDisorientStartup);
        SubscribeLocalEvent<CMUQueenRippleDisorientComponent, ComponentShutdown>(OnRippleDisorientShutdown);
        SubscribeLocalEvent<CMUQueenRippleDisorientComponent, DidEquipHandEvent>(OnRippleDisorientEquipHand);
        SubscribeLocalEvent<CMUQueenRippleDisorientComponent, DidUnequipHandEvent>(OnRippleDisorientUnequipHand);
        SubscribeLocalEvent<CMUQueenBloomSnagComponent, RefreshMovementSpeedModifiersEvent>(OnBloomSnagSpeed);
        SubscribeLocalEvent<CMUQueenBloomSnagComponent, ComponentStartup>(OnBloomSnagStartup);
        SubscribeLocalEvent<CMUQueenBloomSnagComponent, AfterAutoHandleStateEvent>(OnBloomSnagStateHandled);
        SubscribeLocalEvent<CMUQueenBloomSnagComponent, ComponentRemove>(OnBloomSnagRemoved);
        SubscribeLocalEvent<CMUQueenBloomOppressorBuffComponent, RefreshMovementSpeedModifiersEvent>(OnBloomOppressorBuffSpeed);
        SubscribeLocalEvent<CMUQueenBloomOppressorBuffComponent, ComponentStartup>(OnBloomOppressorBuffStartup);
        SubscribeLocalEvent<CMUQueenBloomOppressorBuffComponent, AfterAutoHandleStateEvent>(OnBloomOppressorBuffStateHandled);
        SubscribeLocalEvent<CMUQueenBloomOppressorBuffComponent, ComponentRemove>(OnBloomOppressorBuffRemoved);
        SubscribeLocalEvent<CMUQueenResinLatticeComponent, PreventCollideEvent>(OnLatticePreventCollide);
        SubscribeLocalEvent<CMUQueenResinLatticeComponent, ExaminedEvent>(OnLatticeExamined);
        SubscribeLocalEvent<CMUQueenBroodAegisComponent, ExaminedEvent>(OnBroodAegisExamined);
        SubscribeLocalEvent<CMUQueenBroodAegisRecoveryBuffComponent, ComponentRemove>(OnAegisRecoveryBuffRemoved);
        SubscribeLocalEvent<CMUQueenBroodAegisAuraComponent, ComponentRemove>(OnAegisAuraRemoved);
        SubscribeLocalEvent<CMUQueenBroodAegisAuraComponent, CMGetArmorEvent>(OnAegisGetArmor);
        SubscribeLocalEvent<CMUQueenBroodAegisAuraComponent, GetMeleeDamageEvent>(OnAegisGetMeleeDamage);
        SubscribeLocalEvent<CMUQueenBroodAegisAuraComponent, RMCGetTackleEvent>(OnAegisGetTackle);
    }

    private void OnRoundRestartCleanup(RoundRestartCleanupEvent ev)
    {
        _pendingBloomSnags.Clear();
        _pendingBloomReclaimDeliveries.Clear();
        _aegisDeliveredCasts.Clear();
        _bloomDeliveredCasts.Clear();
        _nextReclamationCastId = 1;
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

            ClearClosingBloomAnchor((queen, abilities));
        }

        if (_pendingBloomSnags.Count > 0)
        {
            for (var i = 0; i < _pendingBloomSnags.Count; i++)
            {
                var (lattice, target, hooker) = _pendingBloomSnags[i];
                ApplyBloomWebSnag(lattice, target, hooker);
            }

            _pendingBloomSnags.Clear();
        }

        if (_pendingBloomReclaimDeliveries.Count > 0)
        {
            for (var i = 0; i < _pendingBloomReclaimDeliveries.Count; i++)
            {
                var (lattice, victim, puller) = _pendingBloomReclaimDeliveries[i];
                ApplyBloomPreyClaimed(lattice, victim, puller);
            }

            _pendingBloomReclaimDeliveries.Clear();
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
                var lattice = SpawnAtPosition(growth.IsHiveWeeds ? "CMUQueenResinLatticeHive" : "CMUQueenResinLattice", growthCoords);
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
                IsInsideVehicleInterior(growthCoords) ||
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

            var coords = SnapToTileCenter(uid.ToCoordinates());
            var origin = _transform.GetMapCoordinates(uid);
            var tileRadius = ripple.IsHiveWeeds ? WeedRippleHiveRadius : WeedRippleRegularRadius;

            if (_timing.CurTime < ripple.ResolvesAt)
            {
                if (_timing.CurTime >= ripple.ResolvesAt - WeedRipplePreSnareWindow)
                    ApplyWeedRippleZoneSlow(ripple, coords, origin, tileRadius, WeedRipplePreSnareSpeedMultiplier);

                continue;
            }

            if (!ripple.Activated)
            {
                ripple.Activated = true;
                ripple.ImpactTile = ripple.BoundWeeds.ContainsKey(ripple.CenterTile)
                    ? ripple.CenterTile
                    : FindNearestSurvivingRippleTile(ripple);
                Dirty(uid, ripple);

                var impactCoords = GetRippleTileCoordinates(coords, ripple.ImpactTile);
                SpawnAtPosition(ripple.IsHiveWeeds ? "CMUQueenWeedRippleHiveShockWaveFx" : "CMUQueenWeedRippleShockWaveFx", impactCoords);
                _audio.PlayPvs(WeedRippleImpactSound, impactCoords);

                ApplyWeedRippleFriendlySurge(ripple, coords, origin, tileRadius);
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
                    if (!IsWeedRippleHostileTarget(ripple.Queen, target))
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
                    var isCenterTile = targetTile == ripple.CenterTile;
                    var isYautja = HasComp<YautjaComponent>(target);

                    var immunity = EnsureComp<CMUQueenWeedRippleImmunityComponent>(target);
                    immunity.ExpiresAt = _timing.CurTime + WeedRippleImmunityDuration;
                    Dirty(target, immunity);

                    // CMU14 balance: Yautja are slowed, dazed, and disoriented by Weed Ripple, but are immune to its knockdown and pull.
                    if (!isYautja)
                    {
                        var knockdownDuration = (targetHiveWeeds ? WeedRippleHiveKnockdownDuration : WeedRippleKnockdownDuration) +
                                                (isCenterTile ? WeedRippleCenterKnockdownBonus : TimeSpan.Zero);
                        _stun.TryKnockdown(target, knockdownDuration, true);
                    }

                    var dazeDuration = targetHiveWeeds ? WeedRippleHiveDazeDuration : WeedRippleDazeDuration;
                    _dazed.TryDaze(target, dazeDuration, refresh: true, stutter: true);
                    ApplyRippleDisorient(target, dazeDuration);

                    ApplyRippleSlow(
                        target,
                        targetHiveWeeds ? WeedRippleHiveSlowDuration : WeedRippleSlowDuration,
                        targetHiveWeeds ? WeedRippleHiveHitSpeedMultiplier : WeedRippleHitSpeedMultiplier);

                    _cameraShake.ShakeCamera(target, targetHiveWeeds ? 10 : 6, 1);

                    var targetXform = Transform(target);
                    var isBuckled = TryComp<BuckleComponent>(target, out var buckle) && buckle.Buckled;
                    if (!isYautja && !targetXform.Anchored && !isBuckled)
                    {
                        var targetPos = targetMap.Position;
                        var toCenter = origin.Position - targetPos;
                        var distToCenter = toCenter.Length();
                        if (distToCenter >= WeedRippleMinPullDistance)
                        {
                            var pullDist = MathF.Min(distToCenter, targetHiveWeeds ? WeedRippleHivePullDistance : WeedRipplePullDistance);
                            var pullFrom = new MapCoordinates(targetPos - toCenter / distToCenter, origin.MapId);
                            _obstacleSlamming.MakeImmune(target);
                            _sizeStun.KnockBack(target, pullFrom, pullDist, pullDist, 8f, ignoreSize: true);
                        }
                    }
                }
            }
            else if (_timing.CurTime > ripple.ExpiresAt &&
                     _timing.CurTime < ripple.LingeringExpiresAt &&
                     Exists(ripple.Queen) &&
                     PruneClearedRippleTiles(uid, ripple))
            {
                ApplyWeedRippleZoneSlow(ripple, coords, origin, tileRadius, WeedRippleLingeringSpeedMultiplier);
            }

            if (_timing.CurTime >= ripple.VisualExpiresAt &&
                (_timing.CurTime >= ripple.LingeringExpiresAt || ripple.AffectedTiles.Count == 0))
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
                ReleaseMapWideRelayBursts(zone.Queen, zone.CastId, zoneOrigin.MapId);
            }

            var reduction = zone.IsHiveWeeds ? ReclamationHiveSlowdownReduction : ReclamationRegularSlowdownReduction;
            var carryDuration = zone.IsHiveWeeds ? ReclamationHiveCarryDuration : ReclamationRegularCarryDuration;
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

                ApplyReclamationBuff(target, zone.Queen, zone.CastId, carryDuration, reduction, zone.IsHiveWeeds);
            }
        }

        var pulseTargets = EntityQueryEnumerator<CMUQueenReclamationPulseComponent>();
        while (pulseTargets.MoveNext(out var target, out var pulse))
        {
            if (_timing.CurTime >= pulse.ExpiresAt || _mobState.IsDead(target))
            {
                ClearReclamationPulledTarget((target, pulse));
                RemComp<CMUQueenReclamationPulseComponent>(target);
                continue;
            }

            var pullingNow = IsActivelyPullingMob(target, out var pulled);
            if (pulse.CurrentPulledTarget is { } tracked && (!pullingNow || tracked != pulled))
                ClearReclamationPulledTarget((target, pulse));

            if (pullingNow &&
                !pulse.AegisDeliveryUsed &&
                pulse.PullStartedOutsideAegis &&
                !_aegisDeliveredCasts.Contains(pulse.CastId) &&
                IsEligibleForAegisDelivery(target, pulled) &&
                IsInsideFriendlyAegisAura(target, pulled))
            {
                TryTriggerAegisBroodReclaimed((target, pulse), pulled);
            }

            if (_timing.CurTime < pulse.NextPullHealAt)
                continue;

            pulse.NextPullHealAt = _timing.CurTime + ReclamationPullHealInterval;
            if (pullingNow)
            {
                _aura.GiveAura(target, ReclamationOutlineColor, ReclamationPullAuraDuration, outlineWidth: 1, flash: true, flashFrequency: 1, flashMinAlpha: 0.25f, flashMaxAlpha: 1f);

                if (HasComp<XenoComponent>(pulled) &&
                    !_mobState.IsDead(pulled) &&
                    _hive.FromSameHive(target, pulled) &&
                    !_flammable.IsOnFire(pulled) &&
                    _xeno.CanHeal(pulled))
                {
                    var heal = pulse.IsHiveWeeds ? ReclamationHivePullHealPerSecond : ReclamationRegularPullHealPerSecond;
                    _xeno.HealDamage(pulled, heal);
                }
            }
        }

        var slowTargets = EntityQueryEnumerator<CMUQueenRippleSlowComponent>();
        while (slowTargets.MoveNext(out var target, out var slow))
        {
            if (_timing.CurTime >= slow.ExpiresAt)
                RemComp<CMUQueenRippleSlowComponent>(target);
        }

        var disorientTargets = EntityQueryEnumerator<CMUQueenRippleDisorientComponent>();
        while (disorientTargets.MoveNext(out var target, out var disorient))
        {
            if (_timing.CurTime >= disorient.ExpiresAt)
                RemComp<CMUQueenRippleDisorientComponent>(target);
        }

        var surgeTargets = EntityQueryEnumerator<CMUQueenRippleXenoSurgeComponent>();
        while (surgeTargets.MoveNext(out var target, out var surge))
        {
            if (_timing.CurTime >= surge.ExpiresAt)
                RemComp<CMUQueenRippleXenoSurgeComponent>(target);
        }

        var immuneTargets = EntityQueryEnumerator<CMUQueenWeedRippleImmunityComponent>();
        while (immuneTargets.MoveNext(out var target, out var immunity))
        {
            if (_timing.CurTime >= immunity.ExpiresAt)
                RemComp<CMUQueenWeedRippleImmunityComponent>(target);
        }

        var snaggedTargets = EntityQueryEnumerator<CMUQueenBloomSnagComponent>();
        while (snaggedTargets.MoveNext(out var target, out var snag))
        {
            if (_timing.CurTime >= snag.ExpiresAt)
                RemComp<CMUQueenBloomSnagComponent>(target);
        }

        var oppressorBuffs = EntityQueryEnumerator<CMUQueenBloomOppressorBuffComponent>();
        while (oppressorBuffs.MoveNext(out var target, out var buff))
        {
            if (_timing.CurTime >= buff.ExpiresAt)
                RemComp<CMUQueenBloomOppressorBuffComponent>(target);
        }

        if (_timing.CurTime >= _nextBloomOppressorBuffUpdate)
        {
            _nextBloomOppressorBuffUpdate = _timing.CurTime + ClosingBloomOppressorBuffUpdateInterval;
            UpdateBloomOppressorBuffs();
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
        component.LingeringExpiresAt = component.ResolvesAt + (hiveWeeds ? WeedRippleHiveLingeringDuration : WeedRippleLingeringDuration);
        component.Radius = tileRadius;
        PopulateWeedRippleTiles(queen, target, tileRadius, component);
        component.ImpactTile = component.CenterTile;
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
            ClearClosingBloomAnchor(queen);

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
                queen.Comp.ClosingBloomAnchorFx = SpawnAtPosition("CMUQueenClosingBloomAnchorFx", target);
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

        var axis = Math.Abs(delta.X) > Math.Abs(delta.Y)
            ? new Vector2(Math.Sign(delta.X), 0)
            : new Vector2(0, Math.Sign(delta.Y));
        var length = (int) MathF.Round(delta.Length());
        var secondIsAnchor = IsClosingBloomAnchor(queen, target);
        if (secondIsAnchor)
            length--;

        var hiveWeeds = OnSameHiveHiveWeeds(queen, anchor) ||
                        OnSameHiveHiveWeeds(queen, target) ||
                        HasSameHiveHiveWeedsOnLine(queen, anchor, axis, Math.Min(Math.Max(length, 1), ClosingBloomHiveMaxLength));
        var maxLength = hiveWeeds ? ClosingBloomHiveMaxLength : ClosingBloomRegularMaxLength;

        if (length < 1 || length > maxLength)
        {
            _popup.PopupCoordinates(Loc.GetString("cmu-xeno-queen-ovi-bloom-length", ("length", maxLength)), target, queen, PopupType.MediumCaution);
            return;
        }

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

        var lifetime = hiveWeeds ? ClosingBloomHiveLifetime : ClosingBloomRegularLifetime;
        _audio.PlayPvs(new SoundCollectionSpecifier("RMCResinBuild"), anchor);
        for (var i = 0; i < segments.Count; i++)
        {
            var coordinates = segments[i];
            var delay = ClosingBloomBaseDelaySeconds + i * ClosingBloomStepDelaySeconds;
            var marker = SpawnAtPosition("CMUQueenClosingBloomTileMarkerFx", coordinates);
            EnsureComp<TimedDespawnComponent>(marker).Lifetime = delay;

            var growthEntity = SpawnAtPosition(null, coordinates);
            var growth = EnsureComp<CMUQueenClosingBloomGrowthComponent>(growthEntity);
            growth.Queen = queen;
            growth.ResolvesAt = _timing.CurTime + TimeSpan.FromSeconds(delay);
            growth.Lifetime = lifetime;
            growth.IsHiveWeeds = hiveWeeds;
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
        var relayHivePowered = false;
        if (!canCast)
        {
            _nearby.Clear();
            _lookup.GetEntitiesInRange(target, 8f, _nearby);
            foreach (var ent in _nearby)
            {
                if (!_hive.FromSameHive(queen.Owner, ent))
                    continue;

                var isRelay = (HasComp<HiveLeaderComponent>(ent) && !_mobState.IsDead(ent)) ||
                              HasComp<CMUQueenBroodAegisComponent>(ent);
                if (!isRelay)
                    continue;

                canCast = true;
                if (OnSameHiveHiveWeeds(queen, SnapToTileCenter(_transform.GetMoverCoordinates(ent))))
                    relayHivePowered = true;
            }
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

        var hiveWeeds = OnSameHiveHiveWeeds(queen, target) || relayHivePowered;
        var tileRadius = hiveWeeds ? ReclamationPulseHiveRadius : ReclamationPulseRegularRadius;
        var duration = hiveWeeds ? ReclamationPulseHiveDuration : ReclamationPulseDuration;
        var totalLifetime = (float) (ReclamationPulseTelegraphDuration + duration).TotalSeconds;

        var zoneEntity = SpawnAtPosition(null, target);
        var zone = EnsureComp<CMUQueenReclamationPulseZoneComponent>(zoneEntity);
        zone.Queen = queen;
        zone.CastId = _nextReclamationCastId++;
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

        if (IsInsideVehicleInterior(target))
        {
            _popup.PopupCoordinates(Loc.GetString("cmu-xeno-queen-ovi-aegis-vehicle"), target, queen, PopupType.MediumCaution);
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

    private bool IsInsideVehicleInterior(EntityCoordinates coords)
    {
        return _transform.GetMap(coords) is { } mapUid &&
               HasComp<VehicleInteriorLinkComponent>(mapUid);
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

    private void OnPulseMovementSpeed(Entity<CMUQueenReclamationPulseComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        var mult = IsActivelyPullingMob(ent.Owner, out _)
            ? MathF.Max(ent.Comp.BaseSpeedMultiplier, ent.Comp.PullingSpeedMultiplier)
            : ent.Comp.BaseSpeedMultiplier;

        args.ModifySpeed(mult, mult);
    }

    private void OnPulseGetArmor(Entity<CMUQueenReclamationPulseComponent> ent, ref CMGetArmorEvent args)
    {
        if (!IsActivelyPullingMob(ent.Owner, out _))
            return;

        if (IsWardingArmorExempt(ent.Owner))
            return;

        var bonus = ent.Comp.IsHiveWeeds ? ReclamationHivePullArmorBonus : ReclamationRegularPullArmorBonus;
        if (IsWardingArmorCapped(ent.Owner))
            bonus = Math.Min(bonus, AegisWardingCappedArmorBonus);

        // Do not stack additively with Warding Brood Aegis armor; apply only the delta above any active Aegis bonus.
        if (TryComp<CMUQueenBroodAegisAuraComponent>(ent.Owner, out var aegisAura) &&
            aegisAura.Pheromones == XenoPheromones.Warding)
        {
            var aegisBonus = aegisAura.IsHiveWeeds ? AegisWardingHiveArmorBonus : AegisWardingArmorBonus;
            if (IsWardingArmorCapped(ent.Owner))
                aegisBonus = Math.Min(aegisBonus, AegisWardingCappedArmorBonus);

            bonus = Math.Max(0, bonus - aegisBonus);
        }

        args.XenoArmor += bonus;
    }

    private void OnPulseStartup(Entity<CMUQueenReclamationPulseComponent> ent, ref ComponentStartup args)
    {
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
        _armor.UpdateArmorValue(ent.Owner);
    }

    private void OnPulseStateHandled(Entity<CMUQueenReclamationPulseComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
        _armor.UpdateArmorValue(ent.Owner);
    }

    private void OnPulsePullStarted(Entity<CMUQueenReclamationPulseComponent> ent, ref PullStartedMessage args)
    {
        if (args.PullerUid != ent.Owner)
            return;

        HandleReclamationPullStart(ent, args.PulledUid);
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
        _armor.UpdateArmorValue(ent.Owner);
    }

    private void OnPulsePullStopped(Entity<CMUQueenReclamationPulseComponent> ent, ref PullStoppedMessage args)
    {
        if (args.PullerUid != ent.Owner)
            return;

        ClearReclamationPulledTarget(ent);
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
        _armor.UpdateArmorValue(ent.Owner);
    }

    private void OnPulseRemoved(Entity<CMUQueenReclamationPulseComponent> ent, ref ComponentRemove args)
    {
        ClearReclamationPulledTarget(ent);
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
        _armor.UpdateArmorValue(ent.Owner);

        if (_net.IsServer && !TerminatingOrDeleted(ent.Owner) && !_mobState.IsDead(ent.Owner))
            _popup.PopupEntity(Loc.GetString("cmu-xeno-queen-ovi-pulse-wearoff"), ent.Owner, ent.Owner, PopupType.Small);
    }

    private void OnPulsePullerPreventCollide(Entity<CMUQueenReclamationPulseComponent> ent, ref PreventCollideEvent args)
    {
        if (!IsActivelyPullingMob(ent.Owner, out _))
            return;

        if (HasComp<XenoComponent>(args.OtherEntity) && _hive.FromSameHive(ent.Owner, args.OtherEntity))
            args.Cancelled = true;
    }

    private void OnPulsePulledPreventCollide(Entity<CMUQueenReclamationPulledComponent> ent, ref PreventCollideEvent args)
    {
        var puller = ent.Comp.Puller;
        if (!Exists(puller) || !HasComp<CMUQueenReclamationPulseComponent>(puller))
            return;

        if (HasComp<XenoComponent>(args.OtherEntity) && _hive.FromSameHive(puller, args.OtherEntity))
            args.Cancelled = true;
    }

    private void HandleReclamationPullStart(Entity<CMUQueenReclamationPulseComponent> ent, EntityUid pulled)
    {
        if (!HasComp<MobStateComponent>(pulled) || _mobState.IsDead(pulled))
            return;

        var isFriendlyXeno = HasComp<XenoComponent>(pulled) && _hive.FromSameHive(ent.Owner, pulled);
        var isLivingHostile = !isFriendlyXeno && _xeno.CanAbilityAttackTarget(ent.Owner, pulled);
        if (!isFriendlyXeno && !isLivingHostile)
            return;

        if (ent.Comp.CurrentPulledTarget is { } oldPulled && oldPulled != pulled)
            ClearReclamationPulledTarget(ent);

        ent.Comp.CurrentPulledTarget = pulled;
        ent.Comp.PullStartedOutsideAegis = !IsInsideFriendlyAegisAura(ent.Owner, pulled);

        if (!_net.IsClient)
        {
            var pulledComp = EnsureComp<CMUQueenReclamationPulledComponent>(pulled);
            pulledComp.Puller = ent.Owner;
            Dirty(pulled, pulledComp);
        }

        var isFriendlyWoundedOrCrit = isFriendlyXeno &&
                                      (_mobState.IsCritical(pulled) ||
                                       (TryComp<DamageableComponent>(pulled, out var damage) && _damageable.GetTotalDamage((pulled, damage)) > FixedPoint2.Zero));
        if (!ent.Comp.GrabRefreshUsed && (isFriendlyWoundedOrCrit || isLivingHostile))
        {
            ent.Comp.GrabRefreshUsed = true;
            var carryDuration = ent.Comp.IsHiveWeeds ? ReclamationHiveCarryDuration : ReclamationRegularCarryDuration;
            ent.Comp.ExpiresAt = _timing.CurTime + carryDuration;

            if (!_net.IsClient)
            {
                _aura.GiveAura(ent.Owner, ReclamationOutlineColor, ReclamationPullAuraDuration, outlineWidth: 1, flash: true, flashFrequency: 1, flashMinAlpha: 0.25f, flashMaxAlpha: 1f);
                _audio.PlayPvs(new SoundCollectionSpecifier("XenoMove"), ent.Owner);
                _popup.PopupEntity(Loc.GetString("cmu-xeno-queen-ovi-pulse-grab-surge"), ent.Owner, ent.Owner, PopupType.Small);
            }
        }

        Dirty(ent.Owner, ent.Comp);
    }

    private void ClearReclamationPulledTarget(Entity<CMUQueenReclamationPulseComponent> ent)
    {
        var tracked = ent.Comp.CurrentPulledTarget;
        ent.Comp.CurrentPulledTarget = null;
        ent.Comp.PullStartedOutsideAegis = false;

        if (!_net.IsClient &&
            tracked is { } pulled &&
            Exists(pulled) &&
            TryComp<CMUQueenReclamationPulledComponent>(pulled, out var pulledComp) &&
            pulledComp.Puller == ent.Owner)
        {
            RemComp<CMUQueenReclamationPulledComponent>(pulled);
        }
    }

    private bool IsEligibleForAegisDelivery(EntityUid rescuer, EntityUid target)
    {
        if (!HasComp<XenoComponent>(target) ||
            _mobState.IsDead(target) ||
            !_hive.FromSameHive(rescuer, target))
        {
            return false;
        }

        if (_mobState.IsCritical(target))
            return true;

        if (!TryComp<DamageableComponent>(target, out var damage) ||
            !TryComp<MobThresholdsComponent>(target, out var thresholds) ||
            !_mobThresholds.TryGetIncapThreshold(target, out var threshold, thresholds) ||
            threshold.Value <= FixedPoint2.Zero)
        {
            return false;
        }

        var totalDamage = _damageable.GetTotalDamage((target, damage));
        var remainingFraction = 1f - (float) totalDamage / (float) threshold.Value;
        return remainingFraction <= ReclamationAegisDeliveryHealthRatioThreshold;
    }

    private bool IsInsideFriendlyAegisAura(EntityUid xeno, EntityUid subject)
    {
        var subjectMap = _transform.GetMapCoordinates(subject);
        var nodes = EntityQueryEnumerator<CMUQueenBroodAegisComponent, XenoPheromonesComponent, TransformComponent>();
        while (nodes.MoveNext(out var node, out _, out var pheromones, out var nodeXform))
        {
            if (nodeXform.MapID != subjectMap.MapId || !_hive.FromSameHive(xeno, node))
                continue;

            var nodeMap = _transform.GetMapCoordinates(node, nodeXform);
            var range = MathF.Max(1f, pheromones.PheromonesRange);
            if ((subjectMap.Position - nodeMap.Position).LengthSquared() <= range * range)
                return true;
        }

        return false;
    }

    private void TryTriggerAegisBroodReclaimed(Entity<CMUQueenReclamationPulseComponent> rescuer, EntityUid ally)
    {
        var targetCooldown = EnsureComp<CMUQueenReclamationDeliveryCooldownComponent>(ally);
        if (_timing.CurTime < targetCooldown.NextAegisDeliveryAt)
            return;

        targetCooldown.NextAegisDeliveryAt = _timing.CurTime + ReclamationAegisDeliveryTargetCooldown;
        rescuer.Comp.AegisDeliveryUsed = true;
        _aegisDeliveredCasts.Add(rescuer.Comp.CastId);
        Dirty(rescuer.Owner, rescuer.Comp);

        if (!_flammable.IsOnFire(ally) && _xeno.CanHeal(ally))
            _xeno.HealDamage(ally, ReclamationAegisDeliveryBurstHeal);

        _plasma.RegenPlasma(rescuer.Owner, ReclamationAegisDeliveryRescuerPlasma);
        ReduceQueenReclamationCooldown(rescuer.Comp.Queen, ReclamationAegisDeliveryQueenCooldownRefund);

        SpawnAtPosition("CMUQueenReclamationPulseRelayFx", ally.ToCoordinates());
        _audio.PlayPvs(new SoundCollectionSpecifier("XenoMove"), ally);
        _popup.PopupEntity(Loc.GetString("cmu-xeno-queen-ovi-pulse-aegis-delivered"), rescuer.Owner, rescuer.Owner, PopupType.Medium);
    }

    private void ApplyBloomPreyClaimed(EntityUid lattice, EntityUid victim, EntityUid puller)
    {
        if (!Exists(lattice) || !Exists(victim) || !Exists(puller))
            return;

        if (!TryComp<CMUQueenReclamationPulseComponent>(puller, out var pulse) ||
            pulse.BloomDeliveryUsed ||
            _bloomDeliveredCasts.Contains(pulse.CastId))
        {
            return;
        }

        if (_mobState.IsDead(victim) ||
            _hive.FromSameHive(puller, victim) ||
            !_xeno.CanAbilityAttackTarget(puller, victim))
        {
            return;
        }

        pulse.BloomDeliveryUsed = true;
        _bloomDeliveredCasts.Add(pulse.CastId);
        pulse.ExpiresAt += ReclamationBloomDeliveryCarryBonus;
        Dirty(puller, pulse);

        ReduceQueenReclamationCooldown(pulse.Queen, ReclamationBloomDeliveryQueenCooldownRefund);
        SpawnAtPosition("CMUQueenClosingBloomFx", victim.ToCoordinates());
        _popup.PopupEntity(Loc.GetString("cmu-xeno-queen-ovi-pulse-bloom-claimed"), puller, puller, PopupType.Medium);
    }

    private void ReduceQueenReclamationCooldown(EntityUid queen, TimeSpan reduction)
    {
        if (reduction <= TimeSpan.Zero || !Exists(queen))
            return;

        foreach (var action in _actions.GetActions(queen))
        {
            if (_actions.GetEvent(action) is CMUQueenReclamationPulseActionEvent &&
                action.Comp.Cooldown is { } cooldown)
            {
                var cooldownEnd = cooldown.End - reduction;
                if (cooldownEnd <= _timing.CurTime || cooldownEnd < cooldown.Start)
                    _actions.ClearCooldown(action.AsNullable());
                else
                    _actions.SetCooldown(action.AsNullable(), cooldown.Start, cooldownEnd);
            }
        }
    }

    private bool IsActivelyPullingMob(EntityUid puller, out EntityUid pulled)
    {
        pulled = default;
        if (!TryComp<PullerComponent>(puller, out var pullerComp) ||
            pullerComp.Pulling is not { } target ||
            !HasComp<MobStateComponent>(target) ||
            _mobState.IsDead(target))
        {
            return false;
        }

        pulled = target;
        return true;
    }

    private void OnRippleSlowSpeed(Entity<CMUQueenRippleSlowComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        args.ModifySpeed(ent.Comp.SpeedMultiplier, ent.Comp.SpeedMultiplier);
    }

    private void OnRippleSlowStartup(Entity<CMUQueenRippleSlowComponent> ent, ref ComponentStartup args)
    {
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnRippleSlowStateHandled(Entity<CMUQueenRippleSlowComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnRippleSlowRemoved(Entity<CMUQueenRippleSlowComponent> ent, ref ComponentRemove args)
    {
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnRippleXenoSurgeSpeed(Entity<CMUQueenRippleXenoSurgeComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        args.ModifySpeed(ent.Comp.SpeedMultiplier, ent.Comp.SpeedMultiplier);
    }

    private void OnRippleXenoSurgeStartup(Entity<CMUQueenRippleXenoSurgeComponent> ent, ref ComponentStartup args)
    {
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnRippleXenoSurgeStateHandled(Entity<CMUQueenRippleXenoSurgeComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnRippleXenoSurgeRemoved(Entity<CMUQueenRippleXenoSurgeComponent> ent, ref ComponentRemove args)
    {
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnBloomSnagSpeed(Entity<CMUQueenBloomSnagComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        args.ModifySpeed(ent.Comp.SpeedMultiplier, ent.Comp.SpeedMultiplier);
    }

    private void OnBloomSnagStartup(Entity<CMUQueenBloomSnagComponent> ent, ref ComponentStartup args)
    {
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnBloomSnagStateHandled(Entity<CMUQueenBloomSnagComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnBloomSnagRemoved(Entity<CMUQueenBloomSnagComponent> ent, ref ComponentRemove args)
    {
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnBloomOppressorBuffSpeed(Entity<CMUQueenBloomOppressorBuffComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        args.ModifySpeed(ent.Comp.SpeedMultiplier, ent.Comp.SpeedMultiplier);
    }

    private void OnBloomOppressorBuffStartup(Entity<CMUQueenBloomOppressorBuffComponent> ent, ref ComponentStartup args)
    {
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnBloomOppressorBuffStateHandled(Entity<CMUQueenBloomOppressorBuffComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnBloomOppressorBuffRemoved(Entity<CMUQueenBloomOppressorBuffComponent> ent, ref ComponentRemove args)
    {
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnRippleScatterRefresh(Entity<CMUQueenRippleScatterComponent> ent, ref GunRefreshModifiersEvent args)
    {
        args.MinAngle += ent.Comp.AngleIncrease;
        args.MaxAngle += ent.Comp.AngleIncrease;
    }

    private void OnRippleDisorientStartup(Entity<CMUQueenRippleDisorientComponent> ent, ref ComponentStartup args)
    {
        AddRippleScatterToTrackedGuns(ent.Owner, ent.Comp);
    }

    private void OnRippleDisorientShutdown(Entity<CMUQueenRippleDisorientComponent> ent, ref ComponentShutdown args)
    {
        RemoveRippleScatterFromTrackedGuns(ent.Comp);
    }

    private void OnRippleDisorientEquipHand(Entity<CMUQueenRippleDisorientComponent> ent, ref DidEquipHandEvent args)
    {
        AddRippleScatterToTrackedGuns(ent.Owner, ent.Comp);
    }

    private void OnRippleDisorientUnequipHand(Entity<CMUQueenRippleDisorientComponent> ent, ref DidUnequipHandEvent args)
    {
        if (ent.Comp.ModifiedGuns.Remove(args.Unequipped) && RemComp<CMUQueenRippleScatterComponent>(args.Unequipped))
            _gun.RefreshModifiers(args.Unequipped);
    }

    private void AddRippleScatterToTrackedGuns(EntityUid user, CMUQueenRippleDisorientComponent disorient)
    {
        if (!TryComp<HandsComponent>(user, out var hands))
            return;

        foreach (var held in _hands.EnumerateHeld((user, hands)))
        {
            if (!HasComp<GunComponent>(held))
                continue;

            if (!HasComp<CMUQueenRippleScatterComponent>(held))
            {
                EnsureComp<CMUQueenRippleScatterComponent>(held);
                disorient.ModifiedGuns.Add(held);
            }

            _gun.RefreshModifiers(held);
        }
    }

    private void RemoveRippleScatterFromTrackedGuns(CMUQueenRippleDisorientComponent disorient)
    {
        foreach (var gun in disorient.ModifiedGuns)
        {
            if (TerminatingOrDeleted(gun))
                continue;

            if (RemComp<CMUQueenRippleScatterComponent>(gun))
                _gun.RefreshModifiers(gun);
        }

        disorient.ModifiedGuns.Clear();
    }

    private bool IsWeedRippleHostileTarget(EntityUid queen, EntityUid target)
    {
        return _xeno.CanAbilityAttackTarget(queen, target) && !HasComp<BlackfootFlightComponent>(target);
    }

    private void ApplyRippleSlow(EntityUid target, TimeSpan duration, float speedMultiplier)
    {
        var hadSlow = TryComp<CMUQueenRippleSlowComponent>(target, out var existing);
        var slow = hadSlow ? existing! : EnsureComp<CMUQueenRippleSlowComponent>(target);
        var targetExpiry = _timing.CurTime + duration;
        var changed = !hadSlow;

        if (!hadSlow || _timing.CurTime >= slow.ExpiresAt)
        {
            slow.SpeedMultiplier = speedMultiplier;
            slow.ExpiresAt = targetExpiry;
            changed = true;
        }
        else if (speedMultiplier < slow.SpeedMultiplier)
        {
            slow.SpeedMultiplier = speedMultiplier;
            if (slow.ExpiresAt < targetExpiry)
                slow.ExpiresAt = targetExpiry;
            changed = true;
        }
        else if (MathF.Abs(speedMultiplier - slow.SpeedMultiplier) < 0.001f && slow.ExpiresAt < targetExpiry)
        {
            slow.ExpiresAt = targetExpiry;
            changed = true;
        }

        if (changed)
        {
            Dirty(target, slow);
            _movement.RefreshMovementSpeedModifiers(target);
        }
    }

    private void ApplyRippleDisorient(EntityUid target, TimeSpan duration)
    {
        var hadComp = TryComp<CMUQueenRippleDisorientComponent>(target, out var existing);
        var disorient = hadComp ? existing! : EnsureComp<CMUQueenRippleDisorientComponent>(target);
        var targetExpiry = _timing.CurTime + duration;
        if (!hadComp || disorient.ExpiresAt < targetExpiry)
        {
            disorient.ExpiresAt = targetExpiry;
            Dirty(target, disorient);
        }

        AddRippleScatterToTrackedGuns(target, disorient);
    }

    private void ApplyWeedRippleZoneSlow(
        CMUQueenWeedRippleTelegraphComponent ripple,
        EntityCoordinates coords,
        MapCoordinates origin,
        int tileRadius,
        float speedMultiplier)
    {
        if (_transform.GetGrid(coords) is not { } rippleGridUid ||
            !TryComp<MapGridComponent>(rippleGridUid, out var rippleGrid))
        {
            return;
        }

        _nearby.Clear();
        _lookup.GetEntitiesInRange(coords, tileRadius * 1.5f + 0.5f, _nearby);
        foreach (var target in _nearby)
        {
            if (!IsWeedRippleHostileTarget(ripple.Queen, target))
                continue;

            var targetCoords = SnapToTileCenter(_transform.GetMoverCoordinates(target));
            if (targetCoords.EntityId != rippleGridUid)
                continue;

            var targetTile = _map.CoordinatesToTile(rippleGridUid, rippleGrid, targetCoords);
            if (!ripple.BoundWeeds.ContainsKey(targetTile))
                continue;

            if (IsRippleLineBlocked(origin, _transform.GetMapCoordinates(target), ripple.Queen))
                continue;

            ApplyRippleSlow(target, WeedRippleZoneSlowRefreshDuration, speedMultiplier);
        }
    }

    private void ApplyWeedRippleFriendlySurge(
        CMUQueenWeedRippleTelegraphComponent ripple,
        EntityCoordinates coords,
        MapCoordinates origin,
        int tileRadius)
    {
        if (_transform.GetGrid(coords) is not { } rippleGridUid ||
            !TryComp<MapGridComponent>(rippleGridUid, out var rippleGrid))
        {
            return;
        }

        _nearby.Clear();
        _lookup.GetEntitiesInRange(coords, tileRadius * 1.5f + 0.5f, _nearby);
        foreach (var target in _nearby)
        {
            if (!HasComp<XenoComponent>(target) ||
                _mobState.IsDead(target) ||
                !_hive.FromSameHive(ripple.Queen, target) ||
                HasComp<XenoAttachedOvipositorComponent>(target))
            {
                continue;
            }

            var targetCoords = SnapToTileCenter(_transform.GetMoverCoordinates(target));
            if (targetCoords.EntityId != rippleGridUid)
                continue;

            var targetTile = _map.CoordinatesToTile(rippleGridUid, rippleGrid, targetCoords);
            if (!ripple.BoundWeeds.TryGetValue(targetTile, out var boundWeed))
                continue;

            if (IsRippleLineBlocked(origin, _transform.GetMapCoordinates(target), ripple.Queen))
                continue;

            var tileHiveWeeds = HasComp<HiveWeedsComponent>(boundWeed);
            var duration = tileHiveWeeds ? WeedRippleHiveXenoSurgeDuration : WeedRippleXenoSurgeDuration;
            var hadSurge = TryComp<CMUQueenRippleXenoSurgeComponent>(target, out var existing);
            var surge = hadSurge ? existing! : EnsureComp<CMUQueenRippleXenoSurgeComponent>(target);
            var targetExpiry = _timing.CurTime + duration;
            if (!hadSurge || surge.ExpiresAt < targetExpiry)
            {
                surge.SpeedMultiplier = WeedRippleXenoSurgeSpeedMultiplier;
                surge.ExpiresAt = targetExpiry;
                Dirty(target, surge);
                _movement.RefreshMovementSpeedModifiers(target);
            }

            if (!_flammable.IsOnFire(target) && _xeno.CanHeal(target))
                _xeno.HealDamage(target, tileHiveWeeds ? WeedRippleHiveXenoSurgeHeal : WeedRippleXenoSurgeHeal);

            _popup.PopupEntity(Loc.GetString("cmu-xeno-queen-ovi-ripple-surge"), target, target, PopupType.Small);
        }
    }

    private Vector2i FindNearestSurvivingRippleTile(CMUQueenWeedRippleTelegraphComponent ripple)
    {
        var bestTile = ripple.CenterTile;
        var bestDistSq = int.MaxValue;
        foreach (var tile in ripple.AffectedTiles)
        {
            var dx = tile.X - ripple.CenterTile.X;
            var dy = tile.Y - ripple.CenterTile.Y;
            var distSq = dx * dx + dy * dy;
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                bestTile = tile;
            }
        }

        return bestTile;
    }

    private EntityCoordinates GetRippleTileCoordinates(EntityCoordinates fallback, Vector2i tile)
    {
        if (_transform.GetGrid(fallback) is not { } gridUid)
            return fallback;

        return new EntityCoordinates(gridUid, new Vector2(tile.X + 0.5f, tile.Y + 0.5f));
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
        // CMU14 balance: Crushers (and strains), Queens, Hedgehog Ravagers, Valkyrie Praetorians, and Vanguard Praetorians do not receive the Brood Aegis Warding armor bonus.
        if (ent.Comp.Pheromones != XenoPheromones.Warding ||
            IsWardingArmorExempt(ent.Owner))
            return;

        // CMU14 balance: High-armor castes (Defenders, Despoilers, Bulls, Burrowers, non-exempt Ravagers,
        // base/Oppressor Praetorians, and Venator Spitters) receive a flat +5 Brood Aegis Warding armor bonus on normal or hive weeds.
        if (IsWardingArmorCapped(ent.Owner))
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
        // CMU14 balance: Carriers (and Eggsac Carriers), Hivelords (and strains), and Warriors (and strains) keep their normal tackle attempts under Frenzy Brood Aegis.
        if (ent.Comp.Pheromones != XenoPheromones.Frenzy ||
            IsCarrier(ent.Owner) ||
            IsHivelord(ent.Owner) ||
            IsWarrior(ent.Owner))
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

    private bool IsBull(EntityUid uid)
    {
        return TryComp<XenoComponent>(uid, out var xeno) && xeno.Role == BullRoleId;
    }

    private bool IsBurrower(EntityUid uid)
    {
        return TryComp<XenoComponent>(uid, out var xeno) && xeno.Role == BurrowerRoleId;
    }

    private bool IsRavager(EntityUid uid)
    {
        return TryComp<XenoComponent>(uid, out var xeno) && xeno.Role == RavagerRoleId;
    }

    private bool IsCappedPraetorian(EntityUid uid)
    {
        var protoId = Prototype(uid)?.ID;
        return protoId == PraetorianPrototypeId || protoId == OppressorPraetorianPrototypeId;
    }

    private bool IsVenatorSpitter(EntityUid uid)
    {
        var protoId = Prototype(uid)?.ID;
        return protoId == VenatorSpitterPrototypeId || protoId == VenatorSpitterHivelessPrototypeId;
    }

    private bool IsWardingArmorExempt(EntityUid uid)
    {
        return IsCrusher(uid) ||
               IsQueen(uid) ||
               IsHedgehogRavager(uid) ||
               IsValkyriePraetorian(uid) ||
               IsVanguardPraetorian(uid);
    }

    private bool IsWardingArmorCapped(EntityUid uid)
    {
        return IsDefender(uid) ||
               IsDespoiler(uid) ||
               IsBull(uid) ||
               IsBurrower(uid) ||
               IsRavager(uid) ||
               IsCappedPraetorian(uid) ||
               IsVenatorSpitter(uid);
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

    private bool IsVanguardPraetorian(EntityUid uid)
    {
        return Prototype(uid)?.ID == VanguardPraetorianPrototypeId;
    }

    private bool IsCarrier(EntityUid uid)
    {
        return TryComp<XenoComponent>(uid, out var xeno) && xeno.Role == CarrierRoleId;
    }

    private bool IsHivelord(EntityUid uid)
    {
        return TryComp<XenoComponent>(uid, out var xeno) && xeno.Role == HivelordRoleId;
    }

    private bool IsWarrior(EntityUid uid)
    {
        return TryComp<XenoComponent>(uid, out var xeno) && xeno.Role == WarriorRoleId;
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

    private bool OnSameHiveHiveWeeds(EntityUid queen, EntityCoordinates coordinates)
    {
        return OnSameHiveWeeds(queen, coordinates) && OnHiveWeeds(coordinates);
    }

    private bool HasSameHiveHiveWeedsOnLine(EntityUid queen, EntityCoordinates anchor, Vector2 axis, int scanLength)
    {
        for (var i = 1; i <= scanLength; i++)
        {
            var coords = new EntityCoordinates(anchor.EntityId, anchor.Position + axis * i);
            if (IsTileBlockedByImpassable(coords))
                break;

            if (OnSameHiveHiveWeeds(queen, coords))
                return true;
        }

        return false;
    }

    private bool IsClosingBloomAnchor(EntityUid queen, EntityCoordinates coordinates)
    {
        // Floor-weeded impassable tiles count as anchors; plain open floor weeds do not.
        if (OnSameHiveWeeds(queen, coordinates) && IsTileBlockedByImpassable(coordinates))
            return true;

        // Weeded walls/windows/frames carry same-hive XenoWallWeedsComponent (or XenoNestSurfaceComponent),
        // and same-hive resin constructs carry XenoConstructionSupportComponent / XenoConstructComponent.
        if (_transform.GetGrid(coordinates) is { } gridUid &&
            TryComp<MapGridComponent>(gridUid, out var grid))
        {
            var indices = _map.CoordinatesToTile(gridUid, grid, coordinates);
            var anchored = _map.GetAnchoredEntitiesEnumerator(gridUid, grid, indices);
            while (anchored.MoveNext(out var ent))
            {
                if (IsClosingBloomAnchorEntity(queen, ent.Value))
                    return true;
            }
        }

        // Keep the fallback lookup strictly inside the target tile so adjacent full-tile resin walls do not bleed over.
        _nearby.Clear();
        _lookup.GetEntitiesInRange(coordinates, 0.35f, _nearby);
        return _nearby.Any(entity => IsClosingBloomAnchorEntity(queen, entity));
    }

    private bool IsClosingBloomAnchorEntity(EntityUid queen, EntityUid entity)
    {
        return !HasComp<CMUQueenResinLatticeComponent>(entity) &&
               _hive.FromSameHive(queen, entity) &&
               (HasComp<XenoWallWeedsComponent>(entity) ||
                HasComp<XenoNestSurfaceComponent>(entity) ||
                HasComp<XenoConstructionSupportComponent>(entity) ||
                HasComp<XenoConstructComponent>(entity));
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
            var axis = Math.Abs(anchorB.Value.Position.X - anchorA.Value.Position.X) > Math.Abs(anchorB.Value.Position.Y - anchorA.Value.Position.Y)
                ? new Vector2(Math.Sign(anchorB.Value.Position.X - anchorA.Value.Position.X), 0)
                : new Vector2(0, Math.Sign(anchorB.Value.Position.Y - anchorA.Value.Position.Y));
            var hiveWeeds = OnSameHiveHiveWeeds(queen, target) ||
                            OnSameHiveHiveWeeds(queen, anchorA.Value) ||
                            OnSameHiveHiveWeeds(queen, anchorB.Value) ||
                            HasSameHiveHiveWeedsOnLine(queen, anchorA.Value, axis, Math.Min(Math.Max(pathLength, 1), ClosingBloomHiveMaxLength));
            var maxLength = hiveWeeds ? ClosingBloomHiveMaxLength : ClosingBloomRegularMaxLength;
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

                var axis = new Vector2(-dir.X, -dir.Y);
                var hiveWeeds = OnSameHiveHiveWeeds(queen, target) ||
                                OnSameHiveHiveWeeds(queen, candidate) ||
                                HasSameHiveHiveWeedsOnLine(queen, candidate, axis, Math.Min(dist, ClosingBloomHiveMaxLength));
                var maxLength = hiveWeeds ? ClosingBloomHiveMaxLength : ClosingBloomRegularMaxLength;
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

    private void ClearClosingBloomAnchor(Entity<CMUQueenOvipositorAbilityComponent> queen)
    {
        if (!_net.IsClient && queen.Comp.ClosingBloomAnchorFx is { } fx && Exists(fx))
            QueueDel(fx);

        queen.Comp.ClosingBloomAnchor = null;
        queen.Comp.ClosingBloomAnchorExpiresAt = TimeSpan.Zero;
        queen.Comp.ClosingBloomAnchorFx = null;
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

    private void ReleaseMapWideRelayBursts(EntityUid queen, uint castId, MapId mapId)
    {
        var leaders = EntityQueryEnumerator<HiveLeaderComponent, TransformComponent>();
        while (leaders.MoveNext(out var leader, out _, out var leaderXform))
        {
            if (leaderXform.MapID != mapId || _mobState.IsDead(leader) || !_hive.FromSameHive(queen, leader))
                continue;

            var leaderCoordinates = SnapToTileCenter(_transform.GetMoverCoordinates(leader));
            var hiveBurst = OnSameHiveHiveWeeds(queen, leaderCoordinates);
            var burstRadius = hiveBurst ? ReclamationPulseHiveRadius : ReclamationPulseRegularRadius;
            var reduction = hiveBurst ? ReclamationHiveSlowdownReduction : ReclamationRegularSlowdownReduction;
            var burstDuration = hiveBurst ? ReclamationHiveLeaderBurstDuration : ReclamationLeaderBurstDuration;

            SpawnAtPosition("CMUQueenReclamationPulseRelayFx", leaderCoordinates);
            _aura.GiveAura(leader, ReclamationOutlineColor, TimeSpan.FromSeconds(1), outlineWidth: 1, flash: true, flashFrequency: 1, flashMinAlpha: 0.1f, flashMaxAlpha: 1f);
            _jitter.DoJitter(leader, TimeSpan.FromSeconds(1), true);
            ApplyReclamationPulse(queen, castId, leaderCoordinates, burstRadius, burstDuration, reduction, hiveBurst);
        }

        var aegises = EntityQueryEnumerator<CMUQueenBroodAegisComponent, TransformComponent>();
        while (aegises.MoveNext(out var node, out _, out var nodeXform))
        {
            if (nodeXform.MapID != mapId || !_hive.FromSameHive(queen, node))
                continue;

            var nodeCoordinates = SnapToTileCenter(_transform.GetMoverCoordinates(node));
            var hiveBurst = OnSameHiveHiveWeeds(queen, nodeCoordinates);
            var burstRadius = hiveBurst ? ReclamationPulseHiveRadius : ReclamationPulseRegularRadius;
            var reduction = hiveBurst ? ReclamationHiveSlowdownReduction : ReclamationRegularSlowdownReduction;
            var burstDuration = hiveBurst ? ReclamationHiveLeaderBurstDuration : ReclamationLeaderBurstDuration;

            SpawnAtPosition("CMUQueenReclamationPulseRelayFx", nodeCoordinates);
            ApplyReclamationPulse(queen, castId, nodeCoordinates, burstRadius, burstDuration, reduction, hiveBurst);
        }
    }

    private void ApplyReclamationPulse(
        EntityUid queen,
        uint castId,
        EntityCoordinates origin,
        float radius,
        TimeSpan duration,
        float slowdownReduction,
        bool isHiveWeeds)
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

            ApplyReclamationBuff(target, queen, castId, duration, slowdownReduction, isHiveWeeds);
        }
    }

    private void ApplyReclamationBuff(EntityUid target, EntityUid queen, uint castId, TimeSpan duration, float slowdownReduction, bool isHiveWeeds)
    {
        var hadPulse = HasComp<CMUQueenReclamationPulseComponent>(target);
        var pulse = EnsureComp<CMUQueenReclamationPulseComponent>(target);
        var isNewCast = !hadPulse || pulse.CastId != castId;
        var targetExpiry = _timing.CurTime + duration;
        var changed = isNewCast;

        if (isNewCast)
        {
            pulse.Queen = queen;
            pulse.CastId = castId;
            pulse.GrabRefreshUsed = false;
            pulse.AegisDeliveryUsed = false;
            pulse.BloomDeliveryUsed = false;
            pulse.NextPullHealAt = _timing.CurTime + ReclamationPullHealInterval;
        }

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

        if (!pulse.IsHiveWeeds && isHiveWeeds)
        {
            pulse.IsHiveWeeds = true;
            changed = true;
        }

        if (MathF.Abs(pulse.BaseSpeedMultiplier - ReclamationBaseSpeedMultiplier) > 0.001f)
        {
            pulse.BaseSpeedMultiplier = ReclamationBaseSpeedMultiplier;
            changed = true;
        }

        if (MathF.Abs(pulse.PullingSpeedMultiplier - ReclamationPullingSpeedMultiplier) > 0.001f)
        {
            pulse.PullingSpeedMultiplier = ReclamationPullingSpeedMultiplier;
            changed = true;
        }

        if (changed)
        {
            Dirty(target, pulse);
            _movement.RefreshMovementSpeedModifiers(target);
            _armor.UpdateArmorValue(target);
        }

        if (isNewCast && IsActivelyPullingMob(target, out var alreadyPulled))
            HandleReclamationPullStart((target, pulse), alreadyPulled);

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
        Entity<MapGridComponent>? gridEnt = null;
        if (_transform.GetGrid(uid.ToCoordinates()) is { } gridUid &&
            TryComp<MapGridComponent>(gridUid, out var grid))
        {
            gridEnt = new Entity<MapGridComponent>(gridUid, grid);
        }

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

            // Preserve tiles whose regular weeds were upgraded in-place to same-hive hive weeds
            // rather than cleared to bare floor.
            if (gridEnt is { } resolvedGrid)
            {
                var tileCoords = new EntityCoordinates(resolvedGrid.Owner, new Vector2(tile.X + 0.5f, tile.Y + 0.5f));
                var currentWeeds = _weeds.GetWeedsOnFloor(resolvedGrid, tileCoords);
                if (currentWeeds != null &&
                    HasComp<HiveWeedsComponent>(currentWeeds.Value.Owner) &&
                    _hive.FromSameHive(ripple.Queen, currentWeeds.Value.Owner))
                {
                    ripple.BoundWeeds[tile] = currentWeeds.Value.Owner;
                    continue;
                }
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

    private void OnLatticePreventCollide(Entity<CMUQueenResinLatticeComponent> ent, ref PreventCollideEvent args)
    {
        var other = args.OtherEntity;

        if (HasComp<XenoComponent>(other) && _hive.FromSameHive(ent.Owner, other))
        {
            args.Cancelled = true;
            return;
        }

        if (IsFriendlyXenoProjectile(ent.Owner, other))
        {
            args.Cancelled = true;
            return;
        }

        if (TryGetFriendlyHooker(ent.Owner, other, out var hooker))
        {
            args.Cancelled = true;
            if (!_net.IsClient)
                _pendingBloomSnags.Add((ent.Owner, other, hooker));
            return;
        }

        // Allow xeno-dragged victims through (and trigger Brood Sanctuary Prey Claimed when a
        // Reclamation-buffed xeno pulls a living hostile through a friendly Closing Bloom).
        if (TryComp<PullableComponent>(other, out var pullable) &&
            pullable.Puller is { } puller &&
            HasComp<XenoComponent>(puller) &&
            _hive.FromSameHive(ent.Owner, puller))
        {
            args.Cancelled = true;
            if (!_net.IsClient &&
                TryComp<CMUQueenReclamationPulseComponent>(puller, out var pullerPulse) &&
                !pullerPulse.BloomDeliveryUsed &&
                !_hive.FromSameHive(puller, other))
            {
                _pendingBloomReclaimDeliveries.Add((ent.Owner, other, puller));
            }
            return;
        }

        // Allow knocked-down or incapacitated victims through without letting
        // healthy standing/prone hostiles casually crawl through the cutoff.
        if (HasComp<KnockedDownComponent>(other) || _mobState.IsIncapacitated(other))
        {
            args.Cancelled = true;
        }
    }

    private bool IsFriendlyXenoProjectile(EntityUid lattice, EntityUid other)
    {
        if (!HasComp<XenoProjectileComponent>(other) && !HasComp<XenoHookOnHitComponent>(other))
            return false;

        if (_hive.FromSameHive(lattice, other))
            return true;

        return TryComp<ProjectileComponent>(other, out var projectile) &&
               projectile.Shooter is { } shooter &&
               _hive.FromSameHive(lattice, shooter);
    }

    private bool TryGetFriendlyHooker(EntityUid lattice, EntityUid target, out EntityUid hooker)
    {
        hooker = default;
        if (!HasComp<XenoHookedComponent>(target) && !HasComp<VictimTailSeizedComponent>(target))
            return false;

        if (TryComp<RMCTetherComponent>(target, out var tether) &&
            tether.TetherOrigin is { } origin &&
            Exists(origin) &&
            HasComp<XenoHookComponent>(origin) &&
            _hive.FromSameHive(lattice, origin))
        {
            hooker = origin;
            return true;
        }

        return false;
    }

    private void ApplyBloomWebSnag(EntityUid lattice, EntityUid target, EntityUid hooker)
    {
        if (!Exists(lattice) || !Exists(target) || !Exists(hooker))
            return;

        if (!_xeno.CanAbilityAttackTarget(hooker, target) || _mobState.IsDead(target))
            return;

        var snag = EnsureComp<CMUQueenBloomSnagComponent>(target);
        if (_timing.CurTime < snag.NextTriggerAt)
            return;

        snag.SpeedMultiplier = ClosingBloomSnagSpeedMultiplier;
        snag.ExpiresAt = _timing.CurTime + ClosingBloomSnagDuration;
        snag.NextTriggerAt = _timing.CurTime + ClosingBloomSnagTriggerCooldown;
        Dirty(target, snag);
        _movement.RefreshMovementSpeedModifiers(target);

        _dazed.TryDaze(target, ClosingBloomSnagDazeDuration, refresh: true);
        SpawnAtPosition("CMUQueenClosingBloomFx", target.ToCoordinates());
        _popup.PopupEntity(Loc.GetString("cmu-xeno-queen-ovi-bloom-snag"), target, target, PopupType.MediumCaution);

        ReduceOppressorBloomCooldowns(hooker, ClosingBloomSnagOppressorCooldownRefund);
    }

    private void ReduceOppressorBloomCooldowns(EntityUid oppressor, TimeSpan reduction)
    {
        if (reduction <= TimeSpan.Zero || !Exists(oppressor))
            return;

        foreach (var action in _actions.GetActions(oppressor))
        {
            var actionEvent = _actions.GetEvent(action);
            if ((actionEvent is XenoTailSeizeActionEvent || actionEvent is XenoAbductActionEvent) &&
                action.Comp.Cooldown is { } cooldown)
            {
                var cooldownEnd = cooldown.End - reduction;
                if (cooldownEnd <= _timing.CurTime || cooldownEnd < cooldown.Start)
                    _actions.ClearCooldown(action.AsNullable());
                else
                    _actions.SetCooldown(action.AsNullable(), cooldown.Start, cooldownEnd);
            }
        }
    }

    private void UpdateBloomOppressorBuffs()
    {
        var lattices = EntityQueryEnumerator<CMUQueenResinLatticeComponent>();
        while (lattices.MoveNext(out var latticeUid, out _))
        {
            _nearby.Clear();
            _lookup.GetEntitiesInRange(latticeUid.ToCoordinates(), ClosingBloomOppressorBuffRange, _nearby);
            foreach (var candidate in _nearby)
            {
                if (!HasComp<XenoHookComponent>(candidate) ||
                    _mobState.IsDead(candidate) ||
                    !_hive.FromSameHive(latticeUid, candidate))
                {
                    continue;
                }

                var hadBuff = HasComp<CMUQueenBloomOppressorBuffComponent>(candidate);
                var buff = EnsureComp<CMUQueenBloomOppressorBuffComponent>(candidate);
                var targetExpiry = _timing.CurTime + ClosingBloomOppressorBuffDuration;
                var speedChanged = !hadBuff || MathF.Abs(buff.SpeedMultiplier - ClosingBloomOppressorBuffSpeedMultiplier) > 0.001f;

                buff.SpeedMultiplier = ClosingBloomOppressorBuffSpeedMultiplier;
                if (buff.ExpiresAt < targetExpiry)
                    buff.ExpiresAt = targetExpiry;

                Dirty(candidate, buff);
                if (speedChanged)
                    _movement.RefreshMovementSpeedModifiers(candidate);
            }
        }
    }
}
