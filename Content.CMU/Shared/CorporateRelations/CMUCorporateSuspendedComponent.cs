using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.CorporateRelations;

/// <summary>
///     WY staff suspended by Internal Affairs pending an investigation. No access works for them,
///     whatever ID they carry, until they're reinstated.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(CMUCorporateSuspensionSystem))]
public sealed partial class CMUCorporateSuspendedComponent : Component
{
    /// <summary>
    ///     Who suspended them, for examine.
    /// </summary>
    [DataField, AutoNetworkedField]
    public string SuspendedBy = string.Empty;
}

/// <summary>
///     An Internal Affairs auditor, who can suspend and reinstate WY staff.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUInternalAffairsComponent : Component;

/// <summary>
///     Internal Affairs' tablet: lists WY staff on the site and suspends or reinstates them.
///     Only auditors can use it.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUInternalAffairsTabletComponent : Component;
