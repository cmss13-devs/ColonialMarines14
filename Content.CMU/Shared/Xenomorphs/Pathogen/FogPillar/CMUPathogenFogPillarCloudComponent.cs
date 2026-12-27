using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.FogPillar;

/// <summary>
/// Marker component on harmless mycelial spore fog clouds spawned by a Mycelial Fog Pillar.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUPathogenFogPillarCloudComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid? SourcePillar;
}
