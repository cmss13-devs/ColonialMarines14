using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Neophyte;

/// <summary>
/// CMSS13 Neophyte / Neomorph passive: slashing a downed/floored enemy applies a brief slow.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUXenoDownedSlashSlowComponent : Component
{
    [DataField, AutoNetworkedField]
    public TimeSpan SlowDuration = TimeSpan.FromSeconds(2);
}
