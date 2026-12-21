using Content.Shared._RMC14.Weapons.Ranged.IFF;
using Content.Shared.NPC.Prototypes;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Threats.Mobs.CLF;

/// <summary>
///     When held and used on a humanoid, opens a prompt asking if they want to join the CLF.
///     Requires ink cartridges loaded in the gun's storage.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class TattooGunComponent : Component
{
    /// <summary>
    ///     Department IDs whose members cannot be tattooed.
    /// </summary>
    [DataField]
    public List<ProtoId<DepartmentPrototype>> BlockedDepartments = new();

    /// <summary>
    ///     Individual job IDs that cannot be tattooed.
    /// </summary>
    [DataField]
    public List<ProtoId<JobPrototype>> BlockedJobs = new()
    {
        "AU14JobGOVFORPlatCo",
        "AU14JobGOVFORAdjutant",
        "AU14JobGOVFORPlatOp",
        "AU14JobGOVFORadvisor",
        "AU14JobGOVFOROfficerIntel",
        "AU14JobGOVFOROfficerLogistics",
        "AU14JobGOVFOROfficerMedical",
        "AU14JobGOVFOROfficerMP",
        "AU14JobGOVFOROfficerEngi",
        "AU14JobGOVFORAuxSupportSynth",
        "AU14JobCivilianColonySynthetic"
    };

    /// <summary>
    ///     Briefing message shown to the recruit.
    /// </summary>
    [DataField]
    public LocId Briefing = "clf-tattoo-recruit-briefing";

    /// <summary>
    ///     Duration of the tattooing DoAfter in seconds.
    /// </summary>
    [DataField]
    public float DoAfterDuration = 10f;

    /// <summary>
    ///     Faction to add to the tattooed target.
    /// </summary>
    [DataField]
    public ProtoId<NpcFactionPrototype> Faction = "CLF";

    [DataField]
    public EntProtoId<IFFFactionComponent> IFF = "FactionCLF";

    /// <summary>
    ///     Mind role prototype to add.
    /// </summary>
    [DataField]
    public string Role = "MindRoleCLFRecruit";

    /// <summary>
    ///     Sound played when the recruit receives their briefing.
    /// </summary>
    [DataField]
    public SoundSpecifier? Sound = new SoundPathSpecifier("/Audio/Ambience/Antag/headrev_start.ogg");
}
