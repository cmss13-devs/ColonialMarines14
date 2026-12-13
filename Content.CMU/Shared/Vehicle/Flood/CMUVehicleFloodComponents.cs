using Content.Shared.DoAfter;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Vehicle.Flood;

public enum CMUVehicleFloodStage : byte
{
    /// <summary>Nothing wrong.</summary>
    Dry,

    /// <summary>Water inside: the engine won't start, and the crew compartment is under water.</summary>
    Flooded,

    /// <summary>Drained, but the engine is full of water. Open the drain plugs with a wrench.</summary>
    Waterlogged,

    /// <summary>Drain plugs out and the engine emptied. Dry and reseat the ignition with a screwdriver.</summary>
    PlugsOut,
}

/// <summary>
/// A ground vehicle that has driven into deep water: it bogs down, its engine floods and cuts out after a few
/// seconds, and if it is left there its interior fills with water. Added when the vehicle first enters deep water.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUVehicleFloodComponent : Component
{
    /// <summary>In deep water right now, so it crawls.</summary>
    [DataField, AutoNetworkedField]
    public bool Bogged;

    [DataField, AutoNetworkedField]
    public CMUVehicleFloodStage Stage;

    /// <summary>When it last entered deep water; null while out of it.</summary>
    [DataField]
    public TimeSpan? DeepSince;

    /// <summary>The engine drowned in deep water and can't restart until the vehicle is out of it.</summary>
    [DataField]
    public bool Stalled;

    /// <summary>The water filling the interior.</summary>
    [DataField]
    public List<EntityUid> Water = new();

    /// <summary>Fractional tiles of water drained, carried between drain steps.</summary>
    [DataField]
    public float DrainCarry;

    [DataField]
    public TimeSpan StallDelay = TimeSpan.FromSeconds(4);

    [DataField]
    public TimeSpan FloodDelay = TimeSpan.FromSeconds(15);

    /// <summary>Top speed multiplier while bogged down.</summary>
    [DataField]
    public float BogSpeed = 0.3f;

    [DataField]
    public EntProtoId WaterPrototype = "CMUOverlayWater";

    [DataField]
    public TimeSpan WrenchTime = TimeSpan.FromSeconds(6);

    [DataField]
    public TimeSpan ScrewTime = TimeSpan.FromSeconds(5);
}

/// <summary>Raised on a vehicle when its engine is about to start. Cancel it to keep the engine off.</summary>
[ByRefEvent]
public record struct CMUVehicleEngineStartAttemptEvent(LocId? Reason = null, bool Cancelled = false);

[Serializable, NetSerializable]
public sealed partial class CMUVehicleFloodWrenchDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class CMUVehicleFloodScrewDoAfterEvent : SimpleDoAfterEvent;
