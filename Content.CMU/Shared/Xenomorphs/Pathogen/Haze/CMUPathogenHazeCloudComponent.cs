using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Haze;

/// <summary>
/// Non-infectious blinding and slowing mycelial fog cloud created by Haze's Spore Shroud.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUPathogenHazeCloudComponent : Component
{
    [DataField, AutoNetworkedField]
    public TimeSpan SlowDuration = TimeSpan.FromSeconds(2);

    [DataField, AutoNetworkedField]
    public TimeSpan BlindDuration = TimeSpan.FromSeconds(2.5);

    [DataField, AutoNetworkedField]
    public TimeSpan TickInterval = TimeSpan.FromSeconds(1);

    [ViewVariables]
    public TimeSpan NextTickAt;

    [ViewVariables]
    public HashSet<EntityUid> ContactedEntities = new();
}
