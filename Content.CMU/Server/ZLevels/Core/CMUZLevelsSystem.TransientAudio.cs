using System.Numerics;
using Content.Shared.CMU14.ZLevels.Core.Components;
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
            PlayDirectAudioOriginal(resolved, parameters, source, user);
            if (!_zLevelsEnabled || !_crossZAudioEnabled || !TryGetZNetwork(map, out _))
                return true;

            var position = _transform.GetWorldPosition(transform);
            ProjectTransientAudioThroughOpenings(resolved, parameters, user, map, position);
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
        ProjectTransientAudioThroughOpenings(sound, parameters, null, map, position);
    }

    private void ProjectTransientAudioThroughOpenings(ResolvedSoundSpecifier sound, AudioParams parameters,
        EntityUid? excluded, EntityUid sourceMap, Vector2 position)
    {
        FindAudioRoutes(sourceMap, position, parameters.MaxDistance, excluded);
        foreach (var (exit, group) in _audioExits)
        {
            CreateZLevelAudioProjection(parameters.WithMaxDistance(group.Remaining), AudioFlags.None,
                sound, group.Audience, exit.Map, exit.Position, parameters.MaxDistance);
        }
    }
}
