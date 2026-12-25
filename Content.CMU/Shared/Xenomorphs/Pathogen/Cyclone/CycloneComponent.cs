using Content.Shared.Damage.Prototypes;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Cyclone;

/// <summary>
/// Harbinger / Archon Cyclone ability.
/// Channels briefly, then executes SpinsPerCycle sweeping hits per "cycle".
/// If the first cycle hits MinHitsForCycles targets, triggers additional
/// expanding cycles — each one wider and slightly weaker.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(CMUXenoCycloneSystem))]
public sealed partial class CMUXenoCycloneComponent : Component
{
    [DataField, AutoNetworkedField]
    public float PlasmaCost = 75f;

    /// <summary>Delay before the first spin fires after activation.</summary>
    [DataField, AutoNetworkedField]
    public TimeSpan ActivationDelay = TimeSpan.FromSeconds(2);

    [DataField, AutoNetworkedField]
    public float BaseRange = 2f;

    [DataField, AutoNetworkedField]
    public float BaseDamage = 30;

    /// <summary>
    /// Optional fixed damage per follow-up cycle. When null, falls back to BaseDamage * CycleDamageMultiplier.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float? CycleDamage;

    /// <summary>Armor penetration on the opening spin; extra cycles use half this value.</summary>
    [DataField, AutoNetworkedField]
    public int ArmorPenetration = 20;

    /// <summary>Damage type dealt by each Cyclone spin tick (Blunt for Harbinger, Piercing for Archon).</summary>
    [DataField, AutoNetworkedField]
    public ProtoId<DamageTypePrototype> DamageType = "Blunt";

    /// <summary>
    /// Number of rapid hit-ticks per cycle.
    /// Each tick deals damage / SpinsPerCycle, fires SpinInterval apart.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int SpinsPerCycle = 3;

    [DataField, AutoNetworkedField]
    public TimeSpan SpinInterval = TimeSpan.FromMilliseconds(250);

    [DataField, AutoNetworkedField]
    public TimeSpan KnockdownTime = TimeSpan.FromSeconds(0.8);

    /// <summary>Slow applied to targets hit by follow-up cycles.</summary>
    [DataField, AutoNetworkedField]
    public TimeSpan CycleSlowTime = TimeSpan.Zero;

    /// <summary>Min targets hit in first cycle to trigger extra cycles.</summary>
    [DataField, AutoNetworkedField]
    public int MinHitsForCycles = 2;

    [DataField, AutoNetworkedField]
    public int ExtraCycles = 3;

    [DataField, AutoNetworkedField]
    public float CycleDamageMultiplier = 0.6f;

    /// <summary>Delay between extra cycles, reduced by CycleDelayReduction each time.</summary>
    [DataField, AutoNetworkedField]
    public TimeSpan CycleDelay = TimeSpan.FromSeconds(3);

    [DataField, AutoNetworkedField]
    public TimeSpan CycleDelayReduction = TimeSpan.FromSeconds(0.4);

    [DataField, AutoNetworkedField]
    public TimeSpan MinCycleDelay = TimeSpan.FromSeconds(1.5);

    /// <summary>Range grows this much per extra cycle.</summary>
    [DataField, AutoNetworkedField]
    public float RangeGrowthPerCycle = 0.75f;

    [DataField, AutoNetworkedField]
    public float MaxRange = 4.5f;

    /// <summary>
    /// Per-cycle shield value granted upon activation (total = CycleShieldValue * ExtraCycles).
    /// Zero disables the shield.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float CycleShieldValue;

    /// <summary>
    /// Per-cycle shield duration (total = (CycleShieldDuration * ExtraCycles) - min(0.5s * ExtraCycles, 2s)).
    /// </summary>
    [DataField, AutoNetworkedField]
    public TimeSpan CycleShieldDuration = TimeSpan.FromSeconds(2);

    /// <summary>If true, immobilizes the caster during the opening ActivationDelay windup.</summary>
    [DataField, AutoNetworkedField]
    public bool ImmobilizeDuringWindup;

    [DataField, AutoNetworkedField]
    public SoundSpecifier WindupSound = new SoundPathSpecifier(
        "/Audio/_RMC14/Xeno/crusher_windup_sound.ogg",
        AudioParams.Default.WithVolume(-3));

    [DataField, AutoNetworkedField]
    public SoundSpecifier SpinHitSound = new SoundPathSpecifier(
        "/Audio/_RMC14/Xeno/alien_tail_attack.ogg",
        AudioParams.Default.WithVolume(-2));

    [DataField, AutoNetworkedField]
    public EntProtoId HitEffect = "RMCEffectTailHit";

    /// <summary>
    /// Animation entity spawned attached to the xeno itself on each spin tick,
    /// so the xeno visibly plays a spin/slash animation rather than only
    /// showing hit effects on targets.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntProtoId? SpinAnimationId = "RMCEffectTailHit";
}

/// <summary>
/// Marker component preventing movement while winding up Cyclone.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUXenoCycloneWindupComponent : Component;
