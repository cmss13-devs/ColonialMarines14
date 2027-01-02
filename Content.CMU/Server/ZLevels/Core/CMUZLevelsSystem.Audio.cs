using Content.Server._RMC14.Vehicle;
using Content.Shared.CMU14.Audio;
using System.Numerics;
using Content.Shared.CMU14.ZLevels;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Spawners;

namespace Content.Server.CMU14.ZLevels.Core;

public sealed partial class CMUZLevelsSystem
{
    private const float CrossZAudioOpeningRadius = 1.5f;
    private static readonly TimeSpan CrossZAudioRefreshInterval = TimeSpan.FromMilliseconds(200);

    [Dependency] private VehicleAudioRelaySystem _vehicleAudio = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private CMUSharedAudioBudgetSystem _audioBudget = default!;

    private readonly HashSet<EntityUid> _pendingZLevelAudio = new();
    private readonly Dictionary<EntityUid, ZLevelAudioSource> _zLevelAudioSources = new();
    private readonly HashSet<EntityUid> _zLevelAudioProjections = new();
    private readonly HashSet<EntityUid> _manualZLevelAudioSources = new();
    private readonly List<EntityUid> _zAudioSourceBuffer = new();
    private readonly List<EntityUid> _zAudioMapBuffer = new();
    private readonly HashSet<EntityUid> _zAudioWantedMaps = new();
    private EntityQuery<TransformComponent> _zAudioXformQuery;
    private bool _crossZAudioEnabled = true;
    private bool _creatingZLevelAudioProjection;
    private bool _zAudioWasEnabled;

    private sealed class ZLevelAudioSource
    {
        public readonly Dictionary<EntityUid, EntityUid> Projections = new();
        public TimeSpan NextRefresh;
        public TimeSpan? AudioStart;
        public TimeSpan? PauseTime;
        public AudioState PlaybackState;
    }

    private void InitAudio()
    {
        _zAudioXformQuery = GetEntityQuery<TransformComponent>();

        Subs.CVar(_config, CMUZLevelsCVars.CrossZAudio, OnCrossZAudioChanged, true);

        SubscribeLocalEvent<AudioComponent, MoveEvent>(OnAudioMove);
        SubscribeLocalEvent<AudioComponent, ComponentShutdown>(OnAudioShutdown);
        SubscribeLocalEvent<CMUZLevelNetworkUpdatedEvent>(OnAudioNetworkUpdated);
    }

    private void OnAudioMove(Entity<AudioComponent> ent, ref MoveEvent args)
    {
        if (!_creatingZLevelAudioProjection && !_zLevelAudioProjections.Contains(ent))
            _vehicleAudio.QueueSound(ent);

        if (_creatingZLevelAudioProjection || _zLevelAudioProjections.Contains(ent) || _manualZLevelAudioSources.Contains(ent) ||
            !_zLevelsEnabled || !_crossZAudioEnabled || args.Component.MapUid is not { } map ||
            !TryGetZNetwork(map, out _))
            return;

        // PlayEntity/PlayStatic/PlayPredicted install audience restrictions after
        // their coordinate setter raises MoveEvent. Inspect only after the call returns.
        _pendingZLevelAudio.Add(ent);
    }

    private void OnAudioShutdown(Entity<AudioComponent> ent, ref ComponentShutdown args)
    {
        _pendingZLevelAudio.Remove(ent);
        RemoveZLevelAudioSource(ent);
        _zLevelAudioProjections.Remove(ent);
        _manualZLevelAudioSources.Remove(ent);
    }

    private void OnCrossZAudioChanged(bool enabled)
    {
        _crossZAudioEnabled = enabled;
    }

    private void OnAudioNetworkUpdated(ref CMUZLevelNetworkUpdatedEvent args)
    {
        QueueExistingCrossZAudio(args.Network.Owner);
    }

    private void QueueExistingCrossZAudio(EntityUid? network = null)
    {
        if (!_zLevelsEnabled || !_crossZAudioEnabled)
            return;

        // Only topology/enabling needs discovery. Ordinary updates never scan all audio.
        var query = EntityQueryEnumerator<AudioComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var audio, out var transform))
        {
            if (_zLevelAudioProjections.Contains(uid) || _manualZLevelAudioSources.Contains(uid) ||
                audio.Global || audio.IncludedEntities != null || TerminatingOrDeleted(uid) ||
                EntityManager.IsQueuedForDeletion(uid) || transform.MapUid is not { } map ||
                !TryGetZNetwork(map, out var membership) ||
                network is { } expected && membership.Value.Owner != expected)
                continue;

            _pendingZLevelAudio.Add(uid);
        }
    }

    private void RemoveZLevelAudioSource(EntityUid source)
    {
        if (!_zLevelAudioSources.Remove(source, out var state))
            return;

        foreach (var projection in state.Projections.Values)
            QueueDel(projection);
    }

    private void UpdateAudio()
    {
        var enabled = _zLevelsEnabled && _crossZAudioEnabled;
        if (enabled && !_zAudioWasEnabled)
            QueueExistingCrossZAudio();
        _zAudioWasEnabled = enabled;

        foreach (var uid in _pendingZLevelAudio)
        {
            if (!_zLevelAudioSources.TryGetValue(uid, out var state))
                _zLevelAudioSources.Add(uid, new ZLevelAudioSource());
            else
                state.NextRefresh = TimeSpan.Zero;
        }
        _pendingZLevelAudio.Clear();

        // The source list is a snapshot: removing audio may invoke shutdown callbacks.
        _zAudioSourceBuffer.Clear();
        _zAudioSourceBuffer.AddRange(_zLevelAudioSources.Keys);
        foreach (var uid in _zAudioSourceBuffer)
        {
            if (!_zLevelAudioSources.TryGetValue(uid, out var state))
                continue;

            if (!_zLevelsEnabled || !_crossZAudioEnabled || TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid) ||
                !TryComp<AudioComponent>(uid, out var audio) || audio.Global ||
                audio.IncludedEntities != null || string.IsNullOrEmpty(audio.FileName) ||
                Transform(uid).MapUid is not { } sourceMap || !TryGetZNetwork(sourceMap, out _))
            {
                RemoveZLevelAudioSource(uid);
                continue;
            }

            // A stopped source can be started again without a MoveEvent.
            if (audio.State == AudioState.Stopped)
            {
                ClearZLevelAudioProjections(state);
                state.NextRefresh = TimeSpan.Zero;
                continue;
            }

            if (_gameTiming.CurTime < state.NextRefresh)
                continue;

            state.NextRefresh = _gameTiming.CurTime + CrossZAudioRefreshInterval;
            var playbackState = audio.State;
            var pauseTime = audio.PauseTime;
            var metadata = MetaData(uid);
            if (metadata.EntityPaused)
            {
                playbackState = AudioState.Paused;
                var entityPauseTime = _gameTiming.CurTime - _meta.GetPauseTime(uid, metadata);
                if (pauseTime == null || entityPauseTime < pauseTime.Value)
                    pauseTime = entityPauseTime;
            }

            _zAudioWantedMaps.Clear();
            var xform = Transform(uid);
            var maxDepth = Math.Min(_maxRenderDepth, MaxZLevelsBelowRendering);
            if (maxDepth > 0 && audio.Params.MaxDistance > 0f)
            {
                var sourcePosition = _transform.GetWorldPosition(xform);
                ProjectCrossZAudioDirection((uid, audio), sourceMap, sourcePosition, state, playbackState, pauseTime, -1, maxDepth);
                ProjectCrossZAudioDirection((uid, audio), sourceMap, sourcePosition, state, playbackState, pauseTime, 1, maxDepth);
            }
            state.AudioStart = audio.AudioStart;
            state.PauseTime = pauseTime;
            state.PlaybackState = playbackState;

            _zAudioMapBuffer.Clear();
            foreach (var (map, _) in state.Projections)
                if (!_zAudioWantedMaps.Contains(map))
                    _zAudioMapBuffer.Add(map);

            foreach (var map in _zAudioMapBuffer)
            {
                QueueDel(state.Projections[map]);
                state.Projections.Remove(map);
            }
        }
        _zAudioSourceBuffer.Clear();
    }

    private void ClearZLevelAudioProjections(ZLevelAudioSource state)
    {
        foreach (var projection in state.Projections.Values)
            QueueDel(projection);
        state.Projections.Clear();
    }

    public void PlayPvsThroughOpenings(SoundSpecifier sound, EntityUid source, int maxDepth = 1)
    {
        if (!PlayPredictedThroughOpenings(sound, source, null, maxDepth: maxDepth))
            _audioSystem.PlayPvs(sound, source);
    }

    public override void ProjectOrdnanceAudioAcrossZ((EntityUid Entity, AudioComponent Component)? played)
    {
        if (played is not { } audio ||
            !_zLevelsEnabled ||
            audio.Component.Global ||
            string.IsNullOrEmpty(audio.Component.FileName) ||
            audio.Component.Params.MaxDistance <= 0f ||
            Transform(audio.Entity).MapUid is not { } sourceMap ||
            !TryGetZNetwork(sourceMap, out var network))
        {
            return;
        }

        // Ordnance is heard through roofs, so the opening-based projection would only double it up.
        _pendingZLevelAudio.Remove(audio.Entity);
        RemoveZLevelAudioSource(audio.Entity);
        _manualZLevelAudioSources.Add(audio.Entity);

        var parameters = audio.Component.Params;
        parameters.Variation = null;
        var position = _transform.GetWorldPosition(audio.Entity);
        var specifier = new ResolvedPathSpecifier(audio.Component.FileName);
        foreach (var (_, map) in GetOrderedNetworkMaps(network.Value))
        {
            if (map == sourceMap)
                continue;

            var filter = BuildCrossZAudioFilter(parameters, audio.Component.ExcludedEntity, map, position);
            if (filter.Count > 0)
                CreateZLevelAudioProjection(parameters, audio.Component.Flags, specifier, filter, map, position);
        }
    }

    private void PlayDirectAudioOriginal(
        ResolvedSoundSpecifier sound,
        AudioParams audioParams,
        EntityUid source,
        EntityUid? excludedEntity)
    {
        var xform = Transform(source);
        if (xform.MapUid is not { } map)
            return;
        if (!audioParams.Loop)
            _vehicleAudio.RelayCMUTransientSound(sound, audioParams, source, excludedEntity);
        // Cross-floor PVS can include the original as well as a projection. Muting the
        // original on the client still allocates an audio source, so restrict it before replication.
        var filter = BuildCrossZAudioFilter(audioParams, excludedEntity, map, _transform.GetWorldPosition(xform));
        filter = _audioBudget.LimitAudience(sound, filter, audioParams);
        if (filter.Count == 0)
            return;
        var original = _audioSystem.PlayEntity(sound, filter, source, false, audioParams);
        if (original is not { } played)
            return;
        _manualZLevelAudioSources.Add(played.Entity);
        _audioBudget.Track(played.Component, filter);
    }

    private void ProjectCrossZAudioDirection(
        Entity<AudioComponent> source,
        EntityUid sourceMap,
        Vector2 sourcePosition,
        ZLevelAudioSource state,
        AudioState playbackState,
        TimeSpan? pauseTime,
        int step,
        int maxDepth)
    {
        Entity<CMUZLevelMapComponent?> currentMap = sourceMap;
        var projectedPosition = sourcePosition;
        var parameters = source.Comp.Params;

        for (var depth = step; Math.Abs(depth) <= maxDepth; depth += step)
        {
            if (!TryMapOffset(currentMap, step, out var targetMap))
                return;

            // The separating surface belongs to the upper map. A solid floor in
            // the destination room must not suppress sound entering from above.
            var surfaceMap = step > 0 ? targetMap.Value.Owner : currentMap.Owner;
            if (!TryAdvanceAudioPath(surfaceMap, ref projectedPosition, ref parameters))
                return;

            var filter = BuildCrossZAudioFilter(parameters, source.Comp.ExcludedEntity, targetMap.Value.Owner, projectedPosition);
            if (filter.Count == 0)
            {
                currentMap = (targetMap.Value.Owner, targetMap.Value.Comp);
                continue;
            }

            _zAudioWantedMaps.Add(targetMap.Value.Owner);
            SynchronizeZLevelAudioProjection(source, state, playbackState, pauseTime, filter, targetMap.Value.Owner, projectedPosition, parameters);
            currentMap = (targetMap.Value.Owner, targetMap.Value.Comp);
        }
    }

    private void SynchronizeZLevelAudioProjection(
        Entity<AudioComponent> source,
        ZLevelAudioSource state,
        AudioState playbackState,
        TimeSpan? pauseTime,
        Filter filter,
        EntityUid map,
        Vector2 position,
        AudioParams parameters)
    {
        // SetupAudio already sampled pitch variation on the source. Sampling again
        // would desynchronize the same sound between floors.
        parameters.Variation = null;
        AudioComponent? projection = null;
        var existing = state.Projections.TryGetValue(map, out var uid) &&
                       !TerminatingOrDeleted(uid) && TryComp(uid, out projection);
        var previousParams = projection?.Params ?? default;
        if (existing && (projection!.FileName != source.Comp.FileName ||
                         !previousParams.WithMaxDistance(parameters.MaxDistance).Equals(parameters) ||
                         !HasSameAudioAudience(projection, filter)))
        {
            QueueDel(uid);
            existing = false;
        }

        if (!existing)
        {
            var result = CreateZLevelAudioProjection(parameters, source.Comp.Flags,
                new ResolvedPathSpecifier(source.Comp.FileName), filter, map, position, source.Comp.Params.MaxDistance);
            if (result is not { } created)
                return;
            uid = created.Entity;
            projection = created.Component;
            state.Projections[map] = uid;
        }
        else if (projection!.Params.MaxDistance != parameters.MaxDistance)
        {
            // Movement can change the distance to the aperture. Retain the
            // playback cursor and update the stock stream's range in place.
            // The stock server has no range setter. Only this system's private
            // projection is updated and its replicated params are dirtied below.
#pragma warning disable RA0002
            projection.Params = parameters;
#pragma warning restore RA0002
            Dirty(uid, projection);
        }

        if (existing && TryComp<CMUZAudioProjectionComponent>(uid, out var route) &&
            route.SourceRange != source.Comp.Params.MaxDistance)
        {
            route.SourceRange = source.Comp.Params.MaxDistance;
            Dirty(uid, route);
        }

        _transform.SetCoordinates(uid, new EntityCoordinates(map, position));
        _audioSystem.SetState(uid, playbackState, component: projection);
        // Server audio's dummy source does not mirror Params.Loop into Looping.
        // Owned loops follow the original entity's lifetime, including after resume.
        if (parameters.Loop)
            RemComp<TimedDespawnComponent>(uid);
        if (!existing || state.AudioStart != source.Comp.AudioStart || state.PauseTime != pauseTime ||
            state.PlaybackState != playbackState)
        {
            var elapsed = (float) ((pauseTime ?? _gameTiming.CurTime) - source.Comp.AudioStart).TotalSeconds;
            _audioSystem.SetPlaybackPosition(new Entity<AudioComponent?>(uid, projection), elapsed);
        }
        // Projections belong to a map position, not the source ship's physics
        // grid. Keeping GridAudio makes clients query physics on that map.
        var projectedFlags = source.Comp.Flags & ~AudioFlags.GridAudio;
        if (projection!.Flags != projectedFlags)
        {
            projection.Flags = projectedFlags;
            Dirty(uid, projection);
        }
    }

    private static bool HasSameAudioAudience(AudioComponent projection, Filter filter)
    {
        var included = projection.IncludedEntities;
        if (included == null || included.Count != filter.Count)
            return false;

        foreach (var recipient in filter.Recipients)
            if (recipient.AttachedEntity is not { } entity || !included.Contains(entity))
                return false;

        return true;
    }

    private Filter BuildCrossZAudioFilter(
        AudioParams audioParams,
        EntityUid? excludedEntity,
        EntityUid targetMap,
        Vector2 sourcePosition)
    {
        var maxDistance = audioParams.MaxDistance;
        var maxDistanceSquared = maxDistance * maxDistance;
        var filter = Filter.Empty();

        // Audio follows the eye, including remote cameras and vehicle interiors. An actor
        // lookup near the source misses listeners whose bodies are on another map.
        var listeners = EntityQueryEnumerator<ActorComponent, TransformComponent>();
        while (listeners.MoveNext(out var uid, out var actor, out var xform))
        {
            if (excludedEntity == uid)
                continue;

            TryComp<EyeComponent>(uid, out var eye);
            if (eye?.Target is { } target && _zAudioXformQuery.TryComp(target, out var targetTransform))
                xform = targetTransform;
            if (xform.MapUid != targetMap)
                continue;

            var listenerPosition = _transform.GetWorldPosition(xform) + (eye?.Offset ?? Vector2.Zero);
            if (Vector2.DistanceSquared(listenerPosition, sourcePosition) <= maxDistanceSquared)
                filter.AddPlayer(actor.PlayerSession);
        }
        return filter;
    }

    private (EntityUid Entity, AudioComponent Component)? CreateZLevelAudioProjection(
        AudioParams audioParams,
        AudioFlags flags,
        ResolvedSoundSpecifier specifier,
        Filter filter,
        EntityUid targetMap,
        Vector2 sourcePosition,
        float? sourceRange = null)
    {
        filter = _audioBudget.LimitAudience(specifier, filter, audioParams);
        if (filter.Count == 0)
            return null;

        var wasCreating = _creatingZLevelAudioProjection;
        _creatingZLevelAudioProjection = true;

        try
        {
            var projectedAudio = _audioSystem.PlayStatic(
                specifier,
                filter,
                new EntityCoordinates(targetMap, sourcePosition),
                false,
                audioParams);

            if (projectedAudio is not { } projected)
                return null;

            _zLevelAudioProjections.Add(projected.Entity);
            if (sourceRange is { } range)
            {
                var route = AddComp<CMUZAudioProjectionComponent>(projected.Entity);
                route.SourceRange = range;
                Dirty(projected.Entity, route);
            }
            _audioBudget.Track(projected.Component, filter);
            projected.Component.Flags = flags & ~AudioFlags.GridAudio;

            Dirty(projected.Entity, projected.Component);
            return projected;
        }
        finally
        {
            _creatingZLevelAudioProjection = wasCreating;
        }
    }
}
