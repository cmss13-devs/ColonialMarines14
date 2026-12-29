using Robust.Shared.Utility;

namespace Content.Shared.CMU14.Ops;

[RegisterComponent]
public sealed partial class CMURecoveryCallerComponent : Component
{
    [DataField(required: true)]
    public string Faction = default!;

    [DataField]
    public ResPath Shuttle = new("/Maps/CMU14/Dropships/rmc_ert_pmc_shuttle.yml");

    /// <summary>
    /// Delta-9 boards through the normal doors for this long. Other callers keep their private charter.
    /// </summary>
    [DataField]
    public TimeSpan? StrikeTeamBoardingTime;
}
