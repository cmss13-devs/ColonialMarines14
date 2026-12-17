using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.CorporateRelations;

/// <summary>
///     A Corporate Liaison suspended by Internal Affairs pending an investigation. No access works
///     for them, whatever ID they carry, until they're reinstated.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(CMULiaisonSuspensionSystem))]
public sealed partial class CMULiaisonSuspendedComponent : Component
{
    /// <summary>
    ///     Who suspended them, for examine.
    /// </summary>
    [DataField, AutoNetworkedField]
    public string SuspendedBy = string.Empty;
}

/// <summary>
///     An Internal Affairs auditor, who can suspend and reinstate a site's Corporate Liaison.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUInternalAffairsComponent : Component
{
    /// <summary>
    ///     The jobs this auditor can suspend.
    /// </summary>
    [DataField]
    public List<string> SuspendableJobs = new() { "AU14JobCivilianCorporateLiaison" };
}
