using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared.CMU14.Threats.Mobs.Biomorph;

/// <summary>
///     Holds this nest's independently randomized, fixed spawn interval and
///     next spawn time.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class BiomorphFleshNestComponent : Component
{
	[DataField, AutoNetworkedField]
	public TimeSpan SpawnInterval;

	[DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
	public TimeSpan NextSpawnAt;
}
