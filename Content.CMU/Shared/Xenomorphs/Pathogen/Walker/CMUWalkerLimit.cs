using Robust.Shared;
using Robust.Shared.Configuration;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Walker;

[CVarDefs]
public sealed partial class CMUWalkerCVars : CVars
{
    /// <summary>
    /// Maximum concurrent Walkers per hive. 0 or less means unlimited.
    /// </summary>
    public static readonly CVarDef<int> MaxWalkersPerHive =
        CVarDef.Create("cmu.max_walkers_per_hive", 5, CVar.SERVERONLY);
}

[ByRefEvent]
public record struct CMUWalkerCapacityEvent(EntityUid Injector, bool Full = false);
