namespace Content.Shared.CMU14.ZLevels.Core.Components;

/// <summary>
///     Raised before an active body's vertical simulation, allowing equipment or a ledge grip to control its descent.
/// </summary>
[ByRefEvent]
public record struct CMUZBeforeMovementEvent(float FrameTime)
{
    /// <summary>Keep the current height and velocity for this tick only.</summary>
    public bool Held;
}
