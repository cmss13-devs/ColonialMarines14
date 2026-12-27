using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Walker;

/// <summary>
/// Tracks when a mob entered <see cref="Content.Shared.Mobs.MobState.Dead"/> so
/// Pathogen mycotoxin injection can reject corpses that have decayed past the limit.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class CMUWalkerCorpseAgeComponent : Component
{
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan? DeadSince;
}
