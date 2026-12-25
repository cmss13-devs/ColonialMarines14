using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Archon;

/// <summary>
/// Pathogen Archon caste passive state and configuration.
/// Tracks kill scaling (+1 melee damage per kill up to MaxKills, unlocking
/// Savage superslow at half MaxKills), Yautja melee damage multiplier,
/// birth announcement, and 10-minute death lockout.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(CMUXenoArchonSystem))]
public sealed partial class CMUXenoArchonComponent : Component
{
    [DataField, AutoNetworkedField]
    public int Kills;

    [DataField, AutoNetworkedField]
    public int MaxKills = 20;

    /// <summary>
    /// Melee damage multiplier applied against Yautja before flat kill bonus damage.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float YautjaMeleeMultiplier = 1.5f;

    /// <summary>
    /// Kills required for Savage (XenoScissorCut) to apply superslow.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int SavageSlowUnlockKills = 10;

    /// <summary>
    /// How long after an Archon dies before another Pathogen xeno can evolve into Archon
    /// (8 minutes leaves a 2-minute rally window before the 10-minute hive collapse).
    /// </summary>
    [DataField, AutoNetworkedField]
    public TimeSpan DeathCooldown = TimeSpan.FromMinutes(8);

    [DataField]
    public LocId BirthAnnouncement = "cmu-xeno-birth-archon";

    [DataField]
    public bool AnnouncedBirth;
}
