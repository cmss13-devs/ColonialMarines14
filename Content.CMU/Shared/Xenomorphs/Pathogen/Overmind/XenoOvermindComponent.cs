using Content.Shared.Actions.Components;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Overmind;

/// <summary>
/// Added to a xeno that has become the Pathogen Overmind.
/// Marks them as the hive queen and tracks their linked blight core.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUXenoOvermindComponent : Component
{
    /// <summary>The blight core this Overmind is linked to.</summary>
    [DataField, AutoNetworkedField]
    public EntityUid? LinkedCore;

    /// <summary>
    /// Caste prototype the player transformed from when merging into the Blight Core,
    /// restored if they step down via Exit Overmind.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntProtoId? PreviousCaste;

    /// <summary>
    /// Display name of the caste the player merged from (e.g., "Archon", "Neomorph"),
    /// used in Overmind announcements matching CMSS13 PR #13560.
    /// </summary>
    [DataField, AutoNetworkedField]
    public string? PreviousCasteName;

    /// <summary>
    /// Tracks whether the Archon had already matured before merging into Overmind,
    /// so exiting Overmind restores a mature Archon instead of resetting maturity.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool WasArchonMature;

    /// <summary>
    /// Do-after duration for stepping down from Overmind (CMSS13 PR #13560: 10 seconds).
    /// </summary>
    [DataField, AutoNetworkedField]
    public TimeSpan ExitOvermindDuration = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Round time before the Overmind can manifest a physical form (matches combat Tier 3 unlock: 15 minutes).
    /// Before this, the Overmind remains anchored in Eye form like CMSS13 PR #13560.
    /// </summary>
    [DataField, AutoNetworkedField]
    public TimeSpan PhysicalFormUnlockAt = TimeSpan.FromMinutes(15);

    [DataField, AutoNetworkedField]
    public bool PhysicalFormAnnounced;

    /// <summary>Plasma regenerated per second while anchored in Eye form (matches previous 120/s baseline).</summary>
    [DataField, AutoNetworkedField]
    public float EyeBonusPlasmaPerSecond = 120f;

    /// <summary>Plasma drained per second while manifested in Physical form (~1m 21s max window at 2000 plasma); hitting 0 snaps back to Eye form at the linked core.</summary>
    [DataField, AutoNetworkedField]
    public float PhysicalPlasmaDrainPerSecond = 24.7f;

    /// <summary>Minimum banked plasma required to manifest Physical form.</summary>
    [DataField, AutoNetworkedField]
    public float PhysicalFormMinPlasma = 200f;

    /// <summary>Plasma threshold that triggers a one-time destabilization warning in Physical form.</summary>
    [DataField, AutoNetworkedField]
    public float PhysicalLowPlasmaWarning = 250f;

    /// <summary>Cooldown after leaving Physical form before manifesting again.</summary>
    [DataField, AutoNetworkedField]
    public TimeSpan PhysicalFormCooldown = TimeSpan.FromSeconds(45);

    [DataField]
    public TimeSpan NextPhysicalFormAt;

    [DataField]
    public TimeSpan NextPlasmaTickAt;

    [DataField]
    public bool HasManifestedOnce;

    [DataField]
    public bool LowPlasmaWarned;

    /// <summary>
    /// How long after round start the Overmind must wait before
    /// gaining enhanced cross-map heal abilities.
    /// </summary>
    [DataField, AutoNetworkedField]
    public TimeSpan StrengthensAfter = TimeSpan.FromMinutes(10);

    [DataField, AutoNetworkedField]
    public TimeSpan? StrengthenAt;

    [DataField, AutoNetworkedField]
    public bool Strengthened;

    [DataField, AutoNetworkedField]
    public EntityUid? Eye;

    /// <summary>
    /// Actions granted only in eye (incorporeal) form.
    /// Granted on eye entry, removed on exit.
    /// </summary>
    [DataField, AutoNetworkedField]
    public List<EntProtoId> EyeFormActions = new()
    {
        "CMU14ActionXenoPathogenHeal",
        "CMU14ActionXenoPathogenPheromones",
        "CMU14ActionXenoPathogenWatch",
        "CMU14ActionXenoPathogenRest",
        "CMU14ActionXenoPathogenExpandWeeds",
    };

    /// <summary>Tracks spawned action entities for eye form so we can remove them.</summary>
    [DataField, AutoNetworkedField]
    public Dictionary<EntProtoId, EntityUid> EyeFormActionEntities = new();

    /// <summary>
    /// Actions granted only in physical form.
    /// Granted on physical entry, removed on exit.
    /// </summary>
    [DataField, AutoNetworkedField]
    public List<EntProtoId> PhysicalFormActions = new()
    {
        "CMU14ActionXenoPathogenParalyzingSlash",
        "CMU14ActionXenoPathogenBlightWave",
        "CMU14ActionXenoPathogenWordQueen",
    };

    /// <summary>
    /// Additional physical-form actions unlocked once the Overmind becomes strengthened.
    /// </summary>
    [DataField, AutoNetworkedField]
    public List<EntProtoId> StrengthenedPhysicalFormActions = new();

    /// <summary>Tracks spawned action entities for physical form so we can remove them.</summary>
    [DataField, AutoNetworkedField]
    public Dictionary<EntProtoId, EntityUid> PhysicalFormActionEntities = new();

    // cooldowns of form actions that are currently revoked, so swapping forms can't reset them
    [ViewVariables]
    public Dictionary<EntProtoId, ActionCooldown> FormActionCooldowns = new();

    [DataField, AutoNetworkedField]
    public EntProtoId EyeFormActionOrderId = "CMU14XenoOvermindEyeOrder";

    [DataField, AutoNetworkedField]
    public EntProtoId PhysicalFormActionOrderId = "CMU14XenoOvermindPhysicalOrder";
}