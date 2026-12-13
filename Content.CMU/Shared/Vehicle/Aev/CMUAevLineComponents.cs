using System.Numerics;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Vehicle.Aev;

public enum CMUAevLineKind : byte
{
    Hose,
    Service,
    Tow,
}

/// <summary>
/// A cable run off the back of a vehicle: drawn from the rear of the hull along the ground it was dragged over,
/// to whatever is on the end of it. Lives on its own entity, parented to the vehicle.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUAevCableComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid Vehicle;

    /// <summary>Where the cable ends: the item in someone's hands, or the vehicle it is hooked onto.</summary>
    [DataField, AutoNetworkedField]
    public EntityUid? End;

    /// <summary>Slack lying on the ground between the reel and the end, nearest the reel first, in world space.</summary>
    [DataField, AutoNetworkedField]
    public List<Vector2> Path = new();

    [DataField, AutoNetworkedField]
    public MapId PathMap;

    [DataField, AutoNetworkedField]
    public Color Color = Color.Black;

    /// <summary>Thickness in tiles. A telephone cord is a single pixel; these are a little heavier.</summary>
    [DataField, AutoNetworkedField]
    public float Width = 0.07f;

    [DataField]
    public CMUAevLineKind Kind;

    /// <summary>How much line is on the reel, in tiles.</summary>
    [DataField]
    public float Length = 10f;

    /// <summary>The item on the end while someone carries it.</summary>
    [DataField]
    public EntityUid? Item;
}

/// <summary>The item on the end of a vehicle's cable: a hose nozzle, a service coupling or a tow hook.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUAevLineEndComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid? Cable;

    [DataField, AutoNetworkedField]
    public EntityUid? Vehicle;

    [DataField]
    public CMUAevLineKind Kind;
}

/// <summary>
/// A tow cable on the back of the vehicle. Hook it onto another vehicle and that vehicle is dragged along behind,
/// out of deep water if need be, where its flooded interior drains.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUAevTowComponent : Component
{
    [DataField]
    public EntProtoId HookPrototype = "CMUAevTowHook";

    [DataField]
    public EntityUid? Cable;

    /// <summary>The vehicle on the end of the tow cable.</summary>
    [DataField, AutoNetworkedField]
    public EntityUid? Towed;

    /// <summary>How far, in tiles, the hook can be carried from the hull.</summary>
    [DataField]
    public float LineLength = 8f;

    /// <summary>Gap between the hulls, in tiles, past which the cable pulls taut and drags the towed vehicle.</summary>
    [DataField]
    public float TowGap = 1.5f;

    /// <summary>Past this gap the cable is yanked off, e.g. by a vehicle teleporting or changing level.</summary>
    [DataField]
    public float SnapGap = 6f;

    /// <summary>Water tiles drained from a towed vehicle's interior per second once it is out of deep water.</summary>
    [DataField]
    public float DrainPerSecond = 2f;

    [DataField]
    public TimeSpan TickInterval = TimeSpan.FromSeconds(0.5);

    [DataField]
    public TimeSpan NextTick;

    [DataField]
    public SoundSpecifier? HookSound = new SoundPathSpecifier("/Audio/Effects/metal_slam1.ogg");

    /// <summary>
    /// Top speed multiplier while towing something lighter than this vehicle. Ordinary vehicles have no recovery
    /// winch or low towing gears, so they crawl; a recovery vehicle like the AEV is built for it.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float TowSpeed = 0.45f;

    /// <summary>Further multiplier when the load is as heavy as this vehicle: the most it can tow.</summary>
    [DataField, AutoNetworkedField]
    public float FullLoadSpeed = 0.65f;

    /// <summary>Further multiplier when the towed vehicle is full of water.</summary>
    [DataField, AutoNetworkedField]
    public float FloodedLoadSpeed = 0.8f;

    /// <summary>Further multiplier while the towed vehicle is still being dragged through deep water.</summary>
    [DataField, AutoNetworkedField]
    public float DeepWaterLoadSpeed = 0.75f;
}

/// <summary>How heavy a vehicle is for towing. A vehicle can only tow vehicles no heavier than itself.</summary>
public enum CMUVehicleTowClass : byte
{
    Light,
    Medium,
    Heavy,
}

/// <summary>A vehicle's towing weight. Vehicles without one count as medium.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUVehicleTowClassComponent : Component
{
    [DataField, AutoNetworkedField]
    public CMUVehicleTowClass Class = CMUVehicleTowClass.Medium;

    /// <summary>Tracked vehicles drag their dead tracks and only heavy vehicles can tow them.</summary>
    [DataField, AutoNetworkedField]
    public bool Tracked;
}

/// <summary>On a vehicle hooked onto a tow cable.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUVehicleTowedComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid TowedBy;
}

/// <summary>Sent by a client holding down the trigger on a hose nozzle.</summary>
[Serializable, NetSerializable]
public sealed class CMUAevHoseSprayRequestEvent(NetEntity nozzle, NetCoordinates target) : EntityEventArgs
{
    public readonly NetEntity Nozzle = nozzle;
    public readonly NetCoordinates Target = target;
}

/// <summary>On a vehicle with an AEV's service line coupled onto it.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUVehicleServicedComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid ServicedBy;
}
