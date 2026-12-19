using Content.Shared.FixedPoint;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Haze;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUXenoSporeShroudComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntProtoId CloudPrototype = "CMUPathogenHazeCloud";

    [DataField, AutoNetworkedField]
    public FixedPoint2 PlasmaCost = 75;

    [DataField, AutoNetworkedField]
    public int Radius = 1;

    [DataField, AutoNetworkedField]
    public float Range = 5.5f;

    [DataField]
    public SoundSpecifier? Sound = new SoundPathSpecifier("/Audio/Effects/smoke.ogg");
}
