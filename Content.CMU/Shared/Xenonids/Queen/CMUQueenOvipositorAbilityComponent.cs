using Content.Shared._RMC14.Xenonids.Pheromones;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Xenonids.Queen;

[Serializable, NetSerializable]
public enum CMUQueenBroodAegisVisuals : byte
{
    Active,
}

[RegisterComponent, NetworkedComponent]
[Access(typeof(CMUQueenOvipositorAbilitySystem))]
public sealed partial class CMUQueenOvipositorAbilityComponent : Component
{
    /// <summary>
    /// First point of a Closing Bloom line while the player chooses its endpoint.
    /// This is local targeting state, not persistent round state.
    /// </summary>
    public EntityCoordinates? ClosingBloomAnchor;

    public TimeSpan ClosingBloomAnchorExpiresAt;

    public EntityUid? ClosingBloomAnchorFx;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(CMUQueenOvipositorAbilitySystem))]
public sealed partial class CMUQueenWeedRippleTelegraphComponent : Component
{
    [DataField, AutoNetworkedField]
    public TimeSpan StartedAt;

    [DataField, AutoNetworkedField]
    public TimeSpan ResolvesAt;

    [DataField, AutoNetworkedField]
    public TimeSpan ExpiresAt;

    [DataField, AutoNetworkedField]
    public TimeSpan VisualExpiresAt;

    [DataField, AutoNetworkedField]
    public TimeSpan LingeringExpiresAt;

    [DataField, AutoNetworkedField]
    public bool Activated;

    [DataField, AutoNetworkedField]
    public bool IsHiveWeeds;

    [DataField, AutoNetworkedField]
    public EntityUid Queen;

    [DataField, AutoNetworkedField]
    public float Radius = 2f;

    [DataField, AutoNetworkedField]
    public Vector2i CenterTile;

    [DataField, AutoNetworkedField]
    public Vector2i ImpactTile;

    [DataField, AutoNetworkedField]
    public List<Vector2i> AffectedTiles = new();

    /// <summary>
    /// Server-side map of affected tile coordinates to the specific weed entity present at cast time.
    /// If that weed entity is destroyed before detonation, its tile is permanently pruned from the ripple.
    /// </summary>
    public Dictionary<Vector2i, EntityUid> BoundWeeds = new();
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true)]
[Access(typeof(CMUQueenOvipositorAbilitySystem))]
public sealed partial class CMUQueenReclamationPulseComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid Queen;

    [DataField, AutoNetworkedField]
    public uint CastId;

    [DataField, AutoNetworkedField]
    public TimeSpan ExpiresAt;

    [DataField, AutoNetworkedField]
    public float SlowdownReduction = 0.75f;

    [DataField, AutoNetworkedField]
    public bool IsHiveWeeds;

    [DataField, AutoNetworkedField]
    public float BaseSpeedMultiplier = 1.08f;

    [DataField, AutoNetworkedField]
    public float PullingSpeedMultiplier = 1.10f;

    [DataField, AutoNetworkedField]
    public bool GrabRefreshUsed;

    [DataField, AutoNetworkedField]
    public bool AegisDeliveryUsed;

    [DataField, AutoNetworkedField]
    public bool BloomDeliveryUsed;

    [DataField, AutoNetworkedField]
    public bool PullStartedOutsideAegis;

    [DataField, AutoNetworkedField]
    public EntityUid? CurrentPulledTarget;

    public TimeSpan NextPullHealAt;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(CMUQueenOvipositorAbilitySystem))]
public sealed partial class CMUQueenReclamationPulledComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid Puller;
}

[RegisterComponent]
[Access(typeof(CMUQueenOvipositorAbilitySystem))]
public sealed partial class CMUQueenReclamationDeliveryCooldownComponent : Component
{
    public TimeSpan NextAegisDeliveryAt;
}

[RegisterComponent, NetworkedComponent]
[Access(typeof(CMUQueenOvipositorAbilitySystem))]
public sealed partial class CMUQueenReclamationNoticeCooldownComponent : Component
{
    public TimeSpan NextNoticeAt;
}

[RegisterComponent, NetworkedComponent]
public sealed partial class CMUQueenReclamationPulseTileComponent : Component;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(CMUQueenOvipositorAbilitySystem))]
public sealed partial class CMUQueenReclamationPulseZoneComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid Queen;

    [DataField, AutoNetworkedField]
    public uint CastId;

    [DataField, AutoNetworkedField]
    public int Radius = 3;

    [DataField, AutoNetworkedField]
    public bool IsHiveWeeds;

    [DataField, AutoNetworkedField]
    public bool Activated;

    [DataField, AutoNetworkedField]
    public TimeSpan ActivatesAt;

    [DataField, AutoNetworkedField]
    public TimeSpan ExpiresAt;

    public List<EntityCoordinates> TileCoordinates = new();
    public List<EntityUid> TileMarkers = new();
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(CMUQueenOvipositorAbilitySystem))]
public sealed partial class CMUQueenBroodAegisComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid? Queen;

    [DataField, AutoNetworkedField]
    public TimeSpan NextWeedRegrowth;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(CMUQueenOvipositorAbilitySystem))]
public sealed partial class CMUQueenBroodAegisGrowthComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid Queen;

    [DataField, AutoNetworkedField]
    public TimeSpan ResolvesAt;

    public EntityUid? TelegraphFx;
}

[RegisterComponent, NetworkedComponent]
[Access(typeof(CMUQueenOvipositorAbilitySystem))]
public sealed partial class CMUQueenResinLatticeComponent : Component;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(CMUQueenOvipositorAbilitySystem))]
public sealed partial class CMUQueenClosingBloomGrowthComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid Queen;

    [DataField, AutoNetworkedField]
    public TimeSpan ResolvesAt;

    [DataField, AutoNetworkedField]
    public TimeSpan Lifetime;

    [DataField, AutoNetworkedField]
    public bool IsHiveWeeds;

    public EntityUid? MarkerFx;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true)]
[Access(typeof(CMUQueenOvipositorAbilitySystem))]
public sealed partial class CMUQueenBloomSnagComponent : Component
{
    [DataField, AutoNetworkedField]
    public TimeSpan ExpiresAt;

    [DataField, AutoNetworkedField]
    public float SpeedMultiplier = 0.55f;

    [DataField, AutoNetworkedField]
    public TimeSpan NextTriggerAt;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true)]
[Access(typeof(CMUQueenOvipositorAbilitySystem))]
public sealed partial class CMUQueenBloomOppressorBuffComponent : Component
{
    [DataField, AutoNetworkedField]
    public TimeSpan ExpiresAt;

    [DataField, AutoNetworkedField]
    public float SpeedMultiplier = 1.10f;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true)]
[Access(typeof(CMUQueenOvipositorAbilitySystem))]
public sealed partial class CMUQueenRippleSlowComponent : Component
{
    [DataField, AutoNetworkedField]
    public TimeSpan ExpiresAt;

    [DataField, AutoNetworkedField]
    public float SpeedMultiplier = 0.60f;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(CMUQueenOvipositorAbilitySystem))]
public sealed partial class CMUQueenRippleDisorientComponent : Component
{
    [DataField, AutoNetworkedField]
    public TimeSpan ExpiresAt;

    public readonly HashSet<EntityUid> ModifiedGuns = new();
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(CMUQueenOvipositorAbilitySystem))]
public sealed partial class CMUQueenRippleScatterComponent : Component
{
    [DataField, AutoNetworkedField]
    public Angle AngleIncrease = Angle.FromDegrees(25);
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true)]
[Access(typeof(CMUQueenOvipositorAbilitySystem))]
public sealed partial class CMUQueenRippleXenoSurgeComponent : Component
{
    [DataField, AutoNetworkedField]
    public TimeSpan ExpiresAt;

    [DataField, AutoNetworkedField]
    public float SpeedMultiplier = 1.15f;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(CMUQueenOvipositorAbilitySystem))]
public sealed partial class CMUQueenWeedRippleImmunityComponent : Component
{
    [DataField, AutoNetworkedField]
    public TimeSpan ExpiresAt;
}

[RegisterComponent, NetworkedComponent]
[Access(typeof(CMUQueenOvipositorAbilitySystem))]
public sealed partial class CMUQueenBroodAegisRecoveryBuffComponent : Component
{
    [DataField]
    public bool PreviousHealOffWeeds;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(CMUQueenOvipositorAbilitySystem))]
public sealed partial class CMUQueenBroodAegisAuraComponent : Component
{
    [DataField, AutoNetworkedField]
    public XenoPheromones Pheromones;

    [DataField, AutoNetworkedField]
    public bool IsHiveWeeds;
}
