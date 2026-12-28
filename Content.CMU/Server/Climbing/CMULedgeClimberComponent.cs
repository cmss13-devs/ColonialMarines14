using Content.Shared.DoAfter;
using Robust.Shared.Map;

namespace Content.Server.CMU14.Climbing;

[RegisterComponent, Access(typeof(CMULedgeDescentSystem))]
public sealed partial class CMULedgeClimberComponent : Component
{
    [DataField]
    public TimeSpan ClimbDownTime = TimeSpan.FromSeconds(3);

    [DataField]
    public int RollEndurance = 2;

    [DataField]
    public TimeSpan RollRecovery = TimeSpan.FromSeconds(0.5);

    [DataField]
    public TimeSpan LoadedRollRecovery = TimeSpan.FromSeconds(3);
}

/// <summary>Only present between leaving a specific ledge and releasing the grip or landing the roll.</summary>
[RegisterComponent, UnsavedComponent, Access(typeof(CMULedgeDescentSystem))]
public sealed partial class CMULedgeDescentComponent : Component
{
    public MapCoordinates Origin;
    public MapCoordinates Landing;
    public DoAfterId? Grip;
    public TimeSpan? RollRecovery;
}
