using System.Numerics;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.ZLevels.Core.Components;

/// <summary>
/// One static, transient sound on a deck with several audible exits. The server
/// sends the listener's own exit only. Playback on the client uses normal audio.
/// </summary>
[RegisterComponent, NetworkedComponent, UnsavedComponent]
public sealed partial class CMUZAudioBurstComponent : Component
{
    public override bool SessionSpecific => true;

    // Server only. Recipients at one exit share an immutable state.
    public Dictionary<EntityUid, CMUZAudioBurstState>? Listeners;

    // Client only. Keep the local streams tied to their network lifetime.
    public CMUZAudioBurstState? Playback;
    public List<EntityUid>? Streams;
}

[Serializable, NetSerializable]
public readonly record struct CMUZAudioPlayback(Vector2 Position, AudioParams Parameters);

[Serializable, NetSerializable]
public sealed class CMUZAudioBurstState(
    string file, TimeSpan start, float sourceRange, CMUZAudioPlayback[] exits) : ComponentState
{
    public string File { get; } = file;
    public TimeSpan Start { get; } = start;
    public float SourceRange { get; } = sourceRange;
    public CMUZAudioPlayback[] Exits { get; } = exits;
}
