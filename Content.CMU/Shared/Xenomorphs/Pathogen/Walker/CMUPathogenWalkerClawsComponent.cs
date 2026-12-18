using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Walker;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUPathogenWalkerClawsComponent : Component
{
    [DataField, AutoNetworkedField]
    public TimeSpan DazeDuration = TimeSpan.FromSeconds(2);

    [DataField, AutoNetworkedField]
    public TimeSpan SlowDuration = TimeSpan.FromSeconds(2);
}
