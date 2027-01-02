using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;

namespace Content.Server.CMU14.ZLevels.Core;

public sealed partial class CMUZLevelsSystem
{
    public override bool PlayPredictedThroughOpenings(SoundSpecifier? sound, EntityUid source,
        EntityUid? user, AudioParams? audioParams = null)
    {
        if (sound == null)
            return true;
        var parameters = audioParams ?? sound.Params;
        var transform = Transform(source);
        if (parameters.Loop || transform.MapUid is not { } map)
            return false;

        var resolved = _audioSystem.ResolveSound(sound);
        var creatingProjection = _creatingZLevelAudioProjection;
        _creatingZLevelAudioProjection = true;
        try
        {
            _vehicleAudio.RelayCMUTransientSound(resolved, parameters, source, user);
            var position = _transform.GetWorldPosition(transform);
            var crossDeck = _zLevelsEnabled && _crossZAudioEnabled && TryGetZNetwork(map, out _);
            var direct = crossDeck
                ? FindAudioRoutes(map, position, parameters.MaxDistance, user, includeSource: true)!
                : BuildCrossZAudioFilter(parameters.MaxDistance, user, map, position);
            PlayDirectAudioOriginal(resolved, parameters, source, direct);
            if (crossDeck)
                PlayAudioExits(resolved, parameters);
            return true;
        }
        finally
        {
            _creatingZLevelAudioProjection = creatingProjection;
        }
    }

    public void ProjectExplosionThroughOpenings((EntityUid Entity, AudioComponent Component)? played)
    {
        if (played is not { } audio || !_zLevelsEnabled || !_crossZAudioEnabled ||
            Transform(audio.Entity).MapUid is not { } map || !TryGetZNetwork(map, out _))
            return;

        // PlayStatic is audience-filtered, so the ordinary loop tracker skips it.
        var parameters = audio.Component.Params;
        parameters.Variation = null;
        var sound = new ResolvedPathSpecifier(audio.Component.FileName);
        var position = _transform.GetWorldPosition(audio.Entity);
        FindAudioRoutes(map, position, parameters.MaxDistance, null);
        PlayAudioExits(sound, parameters);
    }
}
