using System.Linq;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Robust.Server.GameStates;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Spawners;

namespace Content.Server.CMU14.ZLevels.Core;

public sealed partial class CMUZLevelsSystem
{
    [Dependency] private PvsOverrideSystem _audioPvs = default!;
    [Dependency] private IRobustRandom _audioRandom = default!;

    private readonly Dictionary<EntityUid, int> _audioExitCounts = new();
    private readonly Dictionary<EntityUid, Entity<CMUZAudioBurstComponent>> _audioBursts = new();

    private void PlayAudioExits(ResolvedSoundSpecifier sound, AudioParams parameters)
    {
        // Only one-shots with different exits on the same deck need this.
        // Loops and moving sources keep their independent playback lifetimes.
        _audioExitCounts.Clear();
        foreach (var exit in _audioExits.Keys)
            _audioExitCounts[exit.Map] = _audioExitCounts.GetValueOrDefault(exit.Map) + 1;

        foreach (var (exit, group) in _audioExits)
        {
            var routed = parameters.WithMaxDistance(group.Remaining);
            if (_audioExitCounts[exit.Map] == 1 || parameters.Loop)
            {
                CreateZLevelAudioProjection(routed, AudioFlags.None,
                    sound, group.Audience, exit.Map, exit.Position, parameters.MaxDistance);
                continue;
            }

            var audience = _audioBudget.LimitAudience(sound, group.Audience, routed);
            if (audience.Count != 0)
                AddBurstExit(sound, routed, parameters.MaxDistance, exit, audience);
        }

        _audioBursts.Clear();
        ReleaseAudioAudiences();
    }

    private void AddBurstExit(ResolvedSoundSpecifier sound, AudioParams parameters, float range,
        AudioExit exit, Filter audience)
    {
        if (!_audioBursts.TryGetValue(exit.Map, out var burst))
        {
            var uid = SpawnAtPosition(null, new EntityCoordinates(exit.Map, exit.Position));
            var component = AddComp<CMUZAudioBurstComponent>(uid);
            component.Listeners = new();
            burst = (uid, component);
            _audioBursts.Add(exit.Map, burst);
            AddComp<TimedDespawnComponent>(uid).Lifetime =
                (float) _audioSystem.GetAudioLength(sound).TotalSeconds + SharedAudioSystem.AudioDespawnBuffer;
        }

        // Match stock SetupAudio. Roll pitch once per audible exit, even
        // though all exits on this deck now share a single server lifetime.
        if (parameters.Variation is { } variation && variation != 0f)
            parameters.Pitch *= (float) _audioRandom.NextGaussian(1, variation);
        var file = _audioSystem.GetAudioPath(sound);
        var state = new CMUZAudioBurstState(file, _gameTiming.CurTime, range,
            [new CMUZAudioPlayback(exit.Position, parameters)]);
        foreach (var recipient in audience.Recipients)
        {
            if (recipient.AttachedEntity is { } listener)
                burst.Comp.Listeners!.Add(listener, state);
        }
        _audioPvs.AddSessionOverrides(burst.Owner, audience);
        _audioBudget.Track(burst.Comp, file, audience);
    }

    private static void OnBurstAttempt(Entity<CMUZAudioBurstComponent> ent, ref ComponentGetStateAttemptEvent args)
    {
        if (args.Player != null && (args.Player.AttachedEntity is not { } uid ||
            ent.Comp.Listeners?.ContainsKey(uid) != true))
            args.Cancelled = true;
    }

    private static void OnBurstGetState(Entity<CMUZAudioBurstComponent> ent, ref ComponentGetState args)
    {
        if (ent.Comp.Listeners is not { Count: > 0 } listeners)
            return;

        if (!args.ReplayState)
        {
            if (args.Player.AttachedEntity is { } uid && listeners.TryGetValue(uid, out var state))
                args.State = state;
            return;
        }

        // Replays previously recorded one entity per distinct exit.
        var first = listeners.Values.First();
        var exits = listeners.Values.Distinct().SelectMany(s => s.Exits).ToArray();
        args.State = new CMUZAudioBurstState(first.File, first.Start, first.SourceRange, exits);
    }
}
