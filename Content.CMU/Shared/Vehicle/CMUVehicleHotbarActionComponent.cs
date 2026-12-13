using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Vehicle;

/// <summary>
/// Marks an action that belongs on the vehicle hotbar a crew seat shows in place of the normal action bar.
/// Without it, only weapon, view, lock, engine and gear actions make it onto that bar.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUVehicleHotbarActionComponent : Component;
