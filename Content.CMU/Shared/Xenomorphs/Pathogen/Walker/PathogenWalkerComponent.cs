using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Walker;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUPathogenWalkerComponent : Component
{
    [DataField, AutoNetworkedField]
    public int MaxRevives = 2;

    [DataField, AutoNetworkedField]
    public int RevivesUsed;

    [DataField, AutoNetworkedField]
    public TimeSpan ReviveDelay = TimeSpan.FromSeconds(60);

    [DataField]
    public EntityUid? Hive;

    [DataField, AutoNetworkedField]
    public TimeSpan? ReviveAt;

    /// <summary>Sickly pale skin tone applied on turning/revive.</summary>
    [DataField, AutoNetworkedField]
    public Color WalkerSkinColor = Color.FromHex("#d6d6ce");

    /// <summary>Glowing eye color applied on turning/revive.</summary>
    [DataField, AutoNetworkedField]
    public Color WalkerEyeColor = Color.FromHex("#8cff6b");

    /// <summary>CM13 brute_mod = 0.6 (minor bullet/melee resistance).</summary>
    [DataField, AutoNetworkedField]
    public float BruteDamageMultiplier = 0.6f;

    /// <summary>CM13 burn_mod = 0.8 (fire does not instantly vaporize walkers).</summary>
    [DataField, AutoNetworkedField]
    public float BurnDamageMultiplier = 0.8f;

    /// <summary>Walk/sprint speed multiplier (slightly faster than base human to offset retained armor slowdown and keep melee Walkers threatening).</summary>
    [DataField, AutoNetworkedField]
    public float MoveSpeedMultiplier = 1.05f;

    /// <summary>CM13 stun_reduction / knock_down_reduction = 10.</summary>
    [DataField, AutoNetworkedField]
    public float StunResistance = 10f;

    [DataField, AutoNetworkedField]
    public bool PreReviveJitterPlayed;

    [DataField, AutoNetworkedField]
    public EntProtoId MarkerPrototype = "CMU14ClothingHeadWalkerMarker";

    [DataField, AutoNetworkedField]
    public EntProtoId ClawsPrototype = "CMU14WeaponWalkerClaws";

    [DataField]
    public EntityUid? MarkerItem;

    /// <summary>Seconds the infected player has to accept before it becomes a ghost role.</summary>
    [DataField, AutoNetworkedField]
    public TimeSpan OfferTimeout = TimeSpan.FromSeconds(30);

    /// <summary>When the offer expires (set server-side on reanimate).</summary>
    [DataField, AutoNetworkedField]
    public TimeSpan? OfferExpiresAt;

    /// <summary>Whether the offer was already resolved (accepted/declined/timed out).</summary>
    [DataField, AutoNetworkedField]
    public bool OfferResolved;

    /// <summary>Extra pry time multiplier when Walkers pry powered airlocks (unpowered doors stay fast).</summary>
    [DataField, AutoNetworkedField]
    public float PoweredPryTimeMultiplier = 1.5f;

    /// <summary>Scale applied to friendly Pathogen pheromone multipliers (half strength on Walkers).</summary>
    [DataField, AutoNetworkedField]
    public float PheromoneEffectScale = 0.5f;

    /// <summary>Effective Frenzy multiplier currently received from nearby friendly emitters.</summary>
    [DataField, AutoNetworkedField]
    public float FrenzyMultiplier;

    /// <summary>Effective Warding multiplier currently received from nearby friendly emitters.</summary>
    [DataField, AutoNetworkedField]
    public float WardingMultiplier;

    /// <summary>Effective Recovery multiplier currently received from nearby friendly emitters.</summary>
    [DataField, AutoNetworkedField]
    public float RecoveryMultiplier;
}
