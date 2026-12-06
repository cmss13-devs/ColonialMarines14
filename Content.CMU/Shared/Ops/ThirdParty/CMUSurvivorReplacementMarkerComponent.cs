using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Threats;

/// <summary>Replaces one member of a selected round-start survivor group at this position.</summary>
[RegisterComponent]
public sealed partial class CMUSurvivorReplacementMarkerComponent : Component
{
    [DataField(required: true)]
    public EntProtoId Survivor;
}
