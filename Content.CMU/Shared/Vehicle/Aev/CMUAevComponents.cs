using Content.Shared.Actions;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Vehicle.Aev;

/// <summary>
/// Makes powered plow demolition against walls a slow, timed push instead of a near-instant one:
/// <see cref="WallSeconds"/> for an ordinary wall, <see cref="ReinforcedSeconds"/> for a tougher one.
/// Walls without a destruction threshold are never broken. The driver hears and sees the push going in.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUWallDemolitionComponent : Component
{
    /// <summary>Seconds of pushing, warmup included, to bring down an ordinary wall.</summary>
    [DataField]
    public float WallSeconds = 3f;

    /// <summary>Seconds of pushing, warmup included, to bring down a reinforced wall.</summary>
    [DataField]
    public float ReinforcedSeconds = 4.5f;

    /// <summary>Removal damage of an ordinary metal wall.</summary>
    [DataField]
    public float ReferenceDamage = 3125f;

    /// <summary>A wall needing more than this many times <see cref="ReferenceDamage"/> counts as reinforced.</summary>
    [DataField]
    public float ReinforcedRatio = 1.25f;

    [DataField]
    public SoundSpecifier? GrindSound = new SoundPathSpecifier("/Audio/Effects/metal_scrape2.ogg",
        AudioParams.Default.WithVariation(0.15f).WithVolume(-2f));

    [DataField]
    public SoundSpecifier? BreakSound = new SoundPathSpecifier("/Audio/Effects/metal_crunch.ogg");

    /// <summary>How often the grinding sound and progress popup repeat while pushing.</summary>
    [DataField]
    public TimeSpan FeedbackInterval = TimeSpan.FromSeconds(1);

    /// <summary>The wall being pushed, for feedback.</summary>
    public EntityUid? Target;

    public TimeSpan LastPush;

    public TimeSpan NextFeedback;

    /// <summary>When the driver may next be told that walls only give way to the front of the vehicle.</summary>
    public TimeSpan NextFrontHint;
}

/// <summary>
/// Sets off armed mines on the ground just ahead of the vehicle while its plow is working and it is driving forward.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUMinePlowComponent : Component
{
    [DataField]
    public TimeSpan CheckInterval = TimeSpan.FromSeconds(0.15);

    /// <summary>How far past the front of the hull the plow reaches, in tiles.</summary>
    [DataField]
    public float Reach = 1f;

    /// <summary>Integrity the plow loses for each mine it sets off.</summary>
    [DataField]
    public float PlowWearPerMine = 40f;

    [DataField]
    public TimeSpan NextCheck;
}

/// <summary>
/// Gives the driver an action to push up a dirt berm across the front of the vehicle with its plow.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUAevBermComponent : Component
{
    [DataField]
    public EntProtoId Action = "CMUActionAevBuildBerm";

    [DataField]
    public EntityUid? DriverAction;

    [DataField]
    public EntProtoId MoundPrototype = "AU14DirtMound";

    [DataField]
    public TimeSpan BuildTime = TimeSpan.FromSeconds(6);

    [DataField]
    public SoundSpecifier? BuildSound = new SoundCollectionSpecifier("CMEntrenchingThud");

    /// <summary>When the berm in progress finishes; null when none is being built.</summary>
    [DataField, AutoNetworkedField]
    public TimeSpan? FinishAt;

    /// <summary>The tile the vehicle was on when it started, so driving off cancels it.</summary>
    [DataField]
    public Vector2i StartTile;
}

public sealed partial class CMUAevBuildBermActionEvent : InstantActionEvent;

/// <summary>
/// The plow blade can be raised for travel or lowered to work. Lowered it slows the vehicle; raised,
/// the plow does nothing (no wall pushing, no mine clearing).
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUAevBladeComponent : Component
{
    [DataField]
    public EntProtoId Action = "CMUActionAevToggleBlade";

    [DataField]
    public EntityUid? DriverAction;

    [DataField, AutoNetworkedField]
    public bool Lowered;

    /// <summary>Top speed, forward and reverse, while the blade is down.</summary>
    [DataField, AutoNetworkedField]
    public float LoweredSpeedMultiplier = 0.6f;

    [DataField]
    public SoundSpecifier? ToggleSound = new SoundPathSpecifier("/Audio/Machines/airlock_creaking.ogg");

    /// <summary>When the driver may next be reminded to lower the blade against a wall.</summary>
    public TimeSpan NextRaisedHint;
}

public sealed partial class CMUAevToggleBladeActionEvent : InstantActionEvent;

/// <summary>
/// A service line from the vehicle to another one parked beside it. While connected and with both engines off,
/// it tops the other vehicle up from this one's external fuel tank and patches its damaged parts. Coupled back onto
/// this vehicle, it only refuels it.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUAevServiceComponent : Component
{
    [DataField]
    public EntProtoId CouplingPrototype = "CMUAevServiceCoupling";

    /// <summary>The service line run out off the reel, if any.</summary>
    [DataField]
    public EntityUid? Cable;

    /// <summary>The vehicle being serviced, if any.</summary>
    [DataField, AutoNetworkedField]
    public EntityUid? Linked;

    /// <summary>How far, in tiles, the line reaches: the coupling can be carried this far from the hull,
    /// and a coupled vehicle stays connected within this gap between the hulls.</summary>
    [DataField]
    public float Range = 8f;

    /// <summary>Units of fuel per second pumped into a coupled vehicle: a full 60u fuel can's worth in 6 seconds.</summary>
    [DataField]
    public float RefuelPerSecond = 10f;

    /// <summary>
    /// Fuel in the external tank the service line draws on, kept apart from the vehicle's own engine fuel. Coupling
    /// the line back onto this vehicle tops its own engine tank up from it. 1200u is twenty fuel cans: two full tanks
    /// for a tank or AEV, or ten for a van.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float ExternalFuel = 1200f;

    [DataField, AutoNetworkedField]
    public float MaxExternalFuel = 1200f;

    /// <summary>Integrity restored per second to each damaged part.</summary>
    [DataField]
    public float RepairPerSecond = 4f;

    /// <summary>Field repairs stop at this fraction of a part's current maximum. A depot does the rest.</summary>
    [DataField]
    public float RepairCapFraction = 0.75f;

    [DataField]
    public TimeSpan TickInterval = TimeSpan.FromSeconds(1);

    public TimeSpan NextTick;
}

/// <summary>
/// Built-in smoke dischargers that put a screen of smoke across the ground ahead of the vehicle.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUAevSmokeComponent : Component
{
    [DataField]
    public EntProtoId Action = "CMUActionAevSmoke";

    [DataField]
    public EntityUid? DriverAction;

    [DataField]
    public EntProtoId SmokePrototype = "CMUSmokeGrenade";

    /// <summary>How far ahead of the hull's centre the screen lands, in tiles.</summary>
    [DataField]
    public float Distance = 4f;

    /// <summary>Spacing, in tiles, between the clouds across the screen.</summary>
    [DataField]
    public float Spacing = 2f;

    [DataField]
    public int Clouds = 3;

    [DataField]
    public SoundSpecifier? LaunchSound = new SoundPathSpecifier("/Audio/Weapons/Guns/Gunshots/grenade_launcher.ogg");

    [DataField]
    public SoundSpecifier? SmokeSound = new SoundPathSpecifier("/Audio/Effects/smoke.ogg");
}

public sealed partial class CMUAevSmokeActionEvent : InstantActionEvent;

/// <summary>
/// A carried assault bridge. Laid, it covers the water ahead with bridge spans; recovered, the spans come back aboard.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUAevBridgeComponent : Component
{
    [DataField]
    public EntProtoId Action = "CMUActionAevBridge";

    [DataField]
    public EntityUid? DriverAction;

    [DataField]
    public EntProtoId SectionPrototype = "CMUAevBridgeSection";

    /// <summary>How many tiles ahead of the hull the bridge reaches.</summary>
    [DataField]
    public int MaxLength = 10;

    [DataField]
    public TimeSpan WorkTime = TimeSpan.FromSeconds(8);

    /// <summary>How far, in tiles, from the hull a span can be to pick the bridge back up.</summary>
    [DataField]
    public float RecoverReach = 2f;

    [DataField]
    public SoundSpecifier? WorkSound = new SoundPathSpecifier("/Audio/Machines/airlock_creaking.ogg");

    /// <summary>Whether the bridge is aboard and ready to lay.</summary>
    [DataField, AutoNetworkedField]
    public bool Carried = true;

    /// <summary>The spans of the laid bridge.</summary>
    [DataField]
    public List<EntityUid> Sections = new();

    /// <summary>When the laying or recovery in progress finishes; null when idle.</summary>
    [DataField, AutoNetworkedField]
    public TimeSpan? FinishAt;

    [DataField]
    public Vector2i StartTile;
}

public sealed partial class CMUAevBridgeActionEvent : InstantActionEvent;

/// <summary>A span of an AEV's assault bridge. Over open space it brings its own decking, and takes it away again.</summary>
[RegisterComponent]
public sealed partial class CMUAevBridgeSectionComponent : Component
{
    /// <summary>Whether this span laid the decking under it over open space.</summary>
    [DataField]
    public bool PlacedTile;
}
