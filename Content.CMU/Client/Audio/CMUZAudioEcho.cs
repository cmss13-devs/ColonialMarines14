using System.Numerics;
using Content.Client.CMU14.Audio;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Robust.Client.Graphics;
using Robust.Shared.Audio.Components;

namespace Content.Goobstation.Client.Audio;

public sealed partial class AreaEchoSystem
{
    [Dependency] private IEyeManager _echoEye = default!;
    [Dependency] private CMUAudioOcclusionSystem _echoStreams = default!;

    // Networked one-shots can finish well before the next area scan. Process
    // only opening projections, after state application, without room raycasts.
    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        if (_unconsciousHearing.Active)
            return;

        var listener = _echoEye.CurrentEye.Position;
        var query = EntityQueryEnumerator<CMUZAudioProjectionComponent, AudioComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var route, out var audio, out var transform))
        {
            // A finished one-shot can remain replicated for another second.
            // Stream updates test for resumption at the normal audio rate.
            if (_echoStreams.Quiet(uid))
                continue;

            var band = -1;
            if (listener.MapId == transform.MapID && CanAudioEcho(audio) && audio.State == AudioState.Playing)
            {
                var distance = Vector2.Distance(listener.Position, _transformSystem.GetWorldPosition(transform));
                band = OpeningEchoBand(route.SourceRange, audio.Params.MaxDistance, distance);
            }

            if (band == route.EchoBand && audio.Auxiliary == route.EchoAuxiliary)
                continue;

            if (band < 0)
            {
                if (route.EchoAuxiliary != null && route.EchoAuxiliary == audio.Auxiliary)
                    _audioEffectSystem.TryRemoveEffect((uid, audio));
            }
            else
            {
                // Playing queries the native OpenAL source. Only ask when we
                // actually need to attach a preset. Retry new streams next
                // frame if the engine has not started them yet.
                if (!audio.Playing)
                    continue;

                _audioEffectSystem.TryAddEffect((uid, audio), DistancePresets[band].Item2);
            }

            route.EchoBand = band;
            route.EchoAuxiliary = audio.Auxiliary;
        }
    }

    internal static int OpeningEchoBand(float sourceRange, float remaining, float listenerDistance)
    {
        if (remaining < 0 || listenerDistance > remaining)
            return -1;

        // Use the existing Hallway through Hangar presets. The first band
        // covers short routes and long routes saturate at the largest preset.
        var travelled = sourceRange - remaining + listenerDistance;
        var band = 0;
        while (band + 1 < DistancePresets.Count && travelled > DistancePresets[band].Item1)
            band++;
        return band;
    }
}
