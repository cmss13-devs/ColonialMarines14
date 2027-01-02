using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.ZLevels.Core.Components;

/// <summary>
/// A positional sound heard through a deck opening. The audio component's
/// remaining range and the original range together give the path already travelled.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, UnsavedComponent]
public sealed partial class CMUZAudioProjectionComponent : Component
{
    [DataField, AutoNetworkedField]
    public float SourceRange;

    // Client-only playback state. A hearing change or a fresh server state
    // can reset the auxiliary without changing the selected distance band.
    public int EchoBand = -1;
    public EntityUid? EchoAuxiliary;
}
