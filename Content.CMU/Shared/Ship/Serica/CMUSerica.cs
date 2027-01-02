using System.Numerics;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared.CMU14.Ship.Serica;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class CMUSericaDeckComponent : Component
{
    [DataField(required: true), AutoNetworkedField]
    public int Level;

    [DataField, AutoNetworkedField]
    public CMUSericaPhase Phase;

    // A synchronized clock keeps the atmosphere continuous when a player changes decks.
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan ApproachStarted;

    // Measured on the same descent clock as the sky and the cabin fixtures.
    // A clear site has no launch at all.
    [AutoNetworkedField] public float? LastLaunch;
    [AutoNetworkedField] public bool PortLaunch;

    public bool Grounded => Phase is CMUSericaPhase.Landed or CMUSericaPhase.Charging or CMUSericaPhase.Liftoff;
}

// Static sprite anchors. The ship's existing PointLight carries the actual color and power.
[RegisterComponent]
public sealed partial class CMUSericaLightComponent : Component
{
    [DataField(required: true)] public Vector2 Lens;
}

[RegisterComponent]
public sealed partial class CMUSericaViewportComponent : Component;

// One world-space projection per incoming ship. The surface may be visible
// from outside the PVS of its center, or to a player joining mid-descent.
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class CMUSericaLandingFieldComponent : Component
{
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan Started;

    [AutoNetworkedField] public bool Touchdown;
    [AutoNetworkedField] public Box2i[] Hull = [];

    public const float DissipationSeconds = 4f;

    public static readonly Vector2i[] Nozzles =
    [
        new(-4, 14), new(4, 14),
        new(-16, 6), new(16, 6),
        new(-16, -9), new(16, -9),
        new(-16, -20), new(16, -20),
        new(-7, -27), new(7, -27),
    ];
}

[RegisterComponent, NetworkedComponent]
public sealed partial class CMUSericaConsoleComponent : Component;

[RegisterComponent]
public sealed partial class CMUSericaArrayComponent : Component;

[RegisterComponent, NetworkedComponent]
public sealed partial class CMUSericaGroundAssaultComponent : Component;

[Serializable, NetSerializable]
public enum CMUSericaPhase : byte
{
    Selecting,
    Orbit,
    Descending,
    Landed,
    Charging,
    Liftoff,
    Withdrawn,
}

[Serializable, NetSerializable]
public enum CMUSericaOrder : byte
{
    Designate,
    Orbit,
    Descend,
    Evacuate,
    Abort,
}

[Serializable, NetSerializable]
public enum CMUSericaUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class CMUSericaOrderMessage(CMUSericaOrder order, Vector2i? site = null) : BoundUserInterfaceMessage
{
    public readonly CMUSericaOrder Order = order;
    public readonly Vector2i? Site = site;
}

// Rejected drafts are private to the operator. Never replace another officer's plan.
[Serializable, NetSerializable]
public sealed class CMUSericaSiteRejected(Vector2i site, Vector2i tile, string message) : BoundUserInterfaceMessage
{
    public readonly Vector2i Site = site;
    public readonly Vector2i Tile = tile;
    public readonly string Message = message;
}

[Serializable, NetSerializable]
public sealed class CMUSericaState(
    CMUSericaPhase phase,
    NetEntity planet,
    Vector2i[] zones,
    Vector2i? site,
    int remaining,
    int clearance,
    int disabled,
    bool emergency,
    Box2i[] clearanceRows,
    int obstacles) : BoundUserInterfaceState
{
    public readonly CMUSericaPhase Phase = phase;
    public readonly NetEntity Planet = planet;
    public readonly Vector2i[] Zones = zones;
    public readonly Vector2i? Site = site;
    public readonly int Remaining = remaining;
    public readonly int Clearance = clearance;
    public readonly int Disabled = disabled;
    public readonly bool Emergency = emergency;
    public readonly Box2i[] ClearanceRows = clearanceRows;
    public readonly int Obstacles = obstacles;

    public const int HalfWidth = 22;
    public const int HalfHeight = 33;
    public const int ZoneRadius = 80;
    public const int ApproachSeconds = 180;
    public const int FirstVolley = 30;
    public const int VolleyInterval = 7;
    public const double FlightSeconds = 4.25;
    public const int AtmosphericEntry = 65;
    public const int ReactorLimit = 6;
    public const int LastAbortSeconds = 600;
}
