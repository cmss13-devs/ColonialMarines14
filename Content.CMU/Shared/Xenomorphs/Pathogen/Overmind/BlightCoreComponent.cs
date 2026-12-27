using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Overmind;

/// <summary>
/// The Pathogen Confluence's equivalent of the Hive Core.
/// Any Pathogen xeno can step on it to become the Overmind (queen)
/// if no Overmind currently exists for the hive.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true), AutoGenerateComponentPause]
public sealed partial class CMUBlightCoreComponent : Component
{
    /// <summary>The xeno currently merged into this core as Overmind.</summary>
    [DataField, AutoNetworkedField]
    public NetEntity? CurrentOvermind;

    /// <summary>Prototype to transform the xeno into on merge.</summary>
    [DataField, AutoNetworkedField]
    public EntProtoId OvermindPrototype = "CMU14XenoOvermind";

    /// <summary>HP of the core structure itself.</summary>
    [DataField, AutoNetworkedField]
    public int MaxHealth = 600;

    /// <summary>
    /// Do-after duration for an Archon or previous Overmind to merge directly into the Blight Core.
    /// Matches CMSS13 PR #13560 (5 seconds).
    /// </summary>
    [DataField, AutoNetworkedField]
    public TimeSpan DirectMergeDuration = TimeSpan.FromSeconds(5);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan LastDamageAnnounceAt = TimeSpan.Zero;
}