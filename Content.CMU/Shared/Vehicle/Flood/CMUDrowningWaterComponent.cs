using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Vehicle.Flood;

/// <summary>
/// Water over your head: anyone breathing who stands in it is told plainly, and often, that they are drowning.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUDrowningWaterComponent : Component
{
    /// <summary>How often the warning repeats for one person.</summary>
    [DataField]
    public TimeSpan WarnEvery = TimeSpan.FromSeconds(4);
}
