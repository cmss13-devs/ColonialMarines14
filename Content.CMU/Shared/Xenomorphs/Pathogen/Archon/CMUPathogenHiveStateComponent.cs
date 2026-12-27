using Robust.Shared.GameStates;
using Robust.Shared.Network;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Archon;

/// <summary>
/// Stored on a Pathogen hive entity to track Archon death lockout cooldown,
/// the last player who served as Overmind (for direct Blight Core re-entry),
/// and preserved Archon kill counts across Overmind transitions.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class CMUPathogenHiveStateComponent : Component
{
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan? LastArchonDeath;

    [DataField, AutoNetworkedField]
    public TimeSpan ArchonDeathCooldown = TimeSpan.FromMinutes(8);

    /// <summary>
    /// Player who last stepped down from Overmind (or roundstart Archon),
    /// allowed to merge directly with a Blight Core via the 5s do-after.
    /// </summary>
    [ViewVariables]
    public NetUserId? LastOvermindUserId;

    /// <summary>
    /// Preserves an Archon's kill stacks if they merge into Overmind and later exit back to Archon.
    /// </summary>
    [ViewVariables]
    public Dictionary<NetUserId, int> SavedArchonKills = new();
}
