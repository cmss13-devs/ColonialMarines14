using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Vehicle.Aev;

/// <summary>
/// A firefighting line reeled on the back of a vehicle. Anyone standing behind the hull can pull the
/// nozzle off and spray from the vehicle's water tank, as far as the line reaches.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUAevHoseReelComponent : Component
{
    [DataField]
    public EntProtoId NozzlePrototype = "CMUAevHoseNozzle";

    /// <summary>The hoses run out off the reel, one per nozzle someone has taken.</summary>
    [DataField]
    public List<EntityUid> Cables = new();

    /// <summary>How many hoses the vehicle carries. Each person can take one at a time.</summary>
    [DataField]
    public int Hoses = 1;

    /// <summary>Units of water in the vehicle's tank.</summary>
    [DataField, AutoNetworkedField]
    public float Water = 3000f;

    [DataField]
    public float MaxWater = 3000f;

    /// <summary>Whether the hose can be taken off from the sides of the hull as well as the back.</summary>
    [DataField]
    public bool SideAccess;

    /// <summary>Units per second the pump draws up while the hull sits in water.</summary>
    [DataField]
    public float PumpPerSecond = 60f;

    /// <summary>Units per second drawn up through the nozzle while it is held in open water.</summary>
    [DataField]
    public float DraftPerSecond = 120f;

    /// <summary>How far, in tiles, whoever holds the nozzle can stray from the water it is drawing from.</summary>
    [DataField]
    public float DraftReach = 1.5f;

    /// <summary>The water the nozzle is drawing the tank back up from, if any.</summary>
    [ViewVariables]
    public MapCoordinates? DraftFrom;

    /// <summary>The nozzle down in the water drawing the tank back up, if any.</summary>
    [ViewVariables]
    public EntityUid? DraftNozzle;

    [DataField]
    public SoundSpecifier? DraftSound = new SoundPathSpecifier("/Audio/Effects/Fluids/slosh.ogg");

    /// <summary>How far, in tiles, the line pays out from the hull before it reels back in.</summary>
    [DataField]
    public float LineLength = 20f;

    [DataField]
    public TimeSpan TickInterval = TimeSpan.FromSeconds(0.25);

    [DataField]
    public TimeSpan NextTick;

    [DataField]
    public SoundSpecifier? ReelSound = new SoundPathSpecifier("/Audio/Effects/rustle1.ogg");
}

/// <summary>
/// A firefighting line's nozzle: clicking open water with it draws the vehicle's tank back up, and using it in hand
/// twists it between a wide spray and a single hard jet.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUAevHoseNozzleComponent : Component
{
    /// <summary>Whether the nozzle is twisted down to a single hard jet instead of a wide spray.</summary>
    [DataField, AutoNetworkedField]
    public bool Narrow;

    [DataField]
    public EntProtoId WideSpray = "CMUAevHoseSpray";

    [DataField]
    public int WideVaporAmount = 3;

    [DataField]
    public float WideVaporSpread = 24f;

    [DataField]
    public float WideDistance = 10f;

    [DataField]
    public EntProtoId NarrowSpray = "CMUAevHoseJet";

    [DataField]
    public int NarrowVaporAmount = 1;

    [DataField]
    public float NarrowVaporSpread;

    [DataField]
    public float NarrowDistance = 12f;

    [DataField]
    public SoundSpecifier? AdjustSound = new SoundPathSpecifier("/Audio/Machines/button.ogg");
}

/// <summary>
/// A hard jet of water from a narrowed hose nozzle. Anyone it hits is knocked off their feet and washed along
/// with it.
/// </summary>
[RegisterComponent]
public sealed partial class CMUAevHoseJetComponent : Component
{
    [DataField]
    public TimeSpan Knockdown = TimeSpan.FromSeconds(2);

    /// <summary>How far, in tiles, someone hit is washed along the jet.</summary>
    [DataField]
    public float ThrowDistance = 2.5f;

    [DataField]
    public float ThrowSpeed = 7f;

    [ViewVariables]
    public HashSet<EntityUid> Hit = new();
}
