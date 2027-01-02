using System.Numerics;
using Content.Shared.CMU14.ZLevels.Core;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;

namespace Content.Server.CMU14.ZLevels.Core;

public sealed partial class CMUZLevelsSystem
{
    // Use the same vertical separation as cross-deck projectile travel.
    private const float AudioDeckHeight = 3f;

    private readonly record struct AudioDeck(EntityUid Surface, EntityUid Target, float HorizontalRange);
    private readonly record struct AudioListener(int Deck, Vector2 Position, ICommonSession Session);
    internal readonly record struct AudioExit(EntityUid Map, Vector2 Position);

    private readonly List<CMUZOpeningPortal> _audioOpenings = new();
    private List<Entity<MapGridComponent>> _audioGrids = new();
    private readonly List<AudioDeck> _audioDecks = new();
    private readonly Dictionary<EntityUid, int> _audioDeckIndices = new();
    private readonly List<AudioListener> _audioListeners = new();
    private readonly CMUAudioPaths _audioPathsA = new();
    private readonly CMUAudioPaths _audioPathsB = new();
    private readonly Dictionary<AudioExit, (float Remaining, Filter Audience)> _audioExits = new();
    private readonly List<Filter> _audioAudiences = new();
    private int _audioAudienceCount;

    // Views into the current routing pass only. The stock server copies each
    // filter into the audio entity and PVS session overrides during playback.
    internal IReadOnlyDictionary<AudioExit, (float Remaining, Filter Audience)> AudioExits => _audioExits;

    private Filter NextAudioAudience()
    {
        // Bound retained storage without imposing any limit on sound sources,
        // openings or listeners. Exceptional extra groups still play normally.
        if (_audioAudienceCount >= 128)
            return Filter.Empty();
        if (_audioAudienceCount == _audioAudiences.Count)
            _audioAudiences.Add(Filter.Empty());
        return _audioAudiences[_audioAudienceCount++];
    }

    private void ReleaseAudioAudiences()
    {
        _audioExits.Clear();
        while (_audioAudienceCount > 0)
            _audioAudiences[--_audioAudienceCount].RemoveWhere(static _ => true);
    }

    // A shot, the original sound and both sides of the Z network share one
    // listener walk. Keep eye positions local to this call, even within a tick.
    internal Filter? FindAudioRoutes(EntityUid map, Vector2 source, float range, EntityUid? excluded,
        bool includeSource = false)
    {
        ReleaseAudioAudiences();
        _audioDecks.Clear();
        _audioDeckIndices.Clear();
        _audioListeners.Clear();
        var below = 0;
        if (float.IsFinite(range) && range >= AudioDeckHeight)
        {
            AppendAudioDecks(map, range, -1);
            below = _audioDecks.Count;
            AppendAudioDecks(map, range, 1);
        }

        if (_audioDecks.Count == 0)
            return includeSource ? BuildCrossZAudioFilter(range, excluded, map, source) : null;

        var direct = includeSource ? NextAudioAudience() : null;
        var lastBelow = -1;
        var lastAbove = -1;
        var actors = EntityQueryEnumerator<ActorComponent, TransformComponent>();
        while (actors.MoveNext(out var uid, out var actor, out var xform))
        {
            if (excluded == uid)
                continue;

            var eye = AudioEye(uid, xform, out var offset);
            if (eye.MapUid is not { } target)
                continue;

            if (target == map)
            {
                if (direct != null && Vector2.DistanceSquared(source, _transform.GetWorldPosition(eye) + offset) <= range * range)
                    direct.AddPlayer(actor.PlayerSession);
                continue;
            }

            if (!_audioDeckIndices.TryGetValue(target, out var i))
                continue;

            // A straight line is the lower bound on every path to this listener.
            var listener = _transform.GetWorldPosition(eye) + offset;
            if (Vector2.Distance(source, listener) > _audioDecks[i].HorizontalRange)
                continue;

            _audioListeners.Add(new AudioListener(i, listener, actor.PlayerSession));
            if (i < below)
                lastBelow = Math.Max(lastBelow, i);
            else
                lastAbove = Math.Max(lastAbove, i);
        }

        FindAudioRoutesInDirection(source, 0, lastBelow);
        FindAudioRoutesInDirection(source, below, lastAbove);
        _audioListeners.Clear();
        return direct;
    }

    private void AppendAudioDecks(EntityUid map, float range, int step)
    {
        Entity<CMUZLevelMapComponent?> current = map;
        for (var budget = range - AudioDeckHeight; budget >= 0 && TryMapOffset(current, step, out var next);
             budget -= AudioDeckHeight)
        {
            var surface = step > 0 ? next.Value.Owner : current.Owner;
            _audioDeckIndices.Add(next.Value.Owner, _audioDecks.Count);
            _audioDecks.Add(new AudioDeck(surface, next.Value.Owner, budget));
            current = (next.Value.Owner, next.Value.Comp);
        }
    }

    private void FindAudioRoutesInDirection(Vector2 source, int first, int last)
    {
        var previous = _audioPathsA;
        var paths = _audioPathsB;
        for (var i = first; i <= last; i++)
        {
            var deck = _audioDecks[i];
            CollectAudioPaths(deck.Surface, source, deck.HorizontalRange, i == first ? null : previous, paths, i == last);
            if (paths.Count == 0)
                return;

            foreach (var listener in _audioListeners)
            {
                if (listener.Deck != i ||
                    !paths.TryBest(listener.Position, deck.HorizontalRange, out var exit, out _))
                    continue;

                // All listeners using this exit share its position, prefix cost
                // and playback. Each listener belongs to exactly one group.
                var key = new AudioExit(deck.Target, exit.Position);
                if (!_audioExits.TryGetValue(key, out var group))
                {
                    group = (deck.HorizontalRange - exit.Travel, NextAudioAudience());
                    _audioExits.Add(key, group);
                }
                group.Audience.AddPlayer(listener.Session);
            }

            (previous, paths) = (paths, previous);
        }
    }

    internal void CollectAudioPaths(EntityUid surface, Vector2 source, float budget,
        CMUAudioPaths? previous, CMUAudioPaths paths, bool final = false)
    {
        paths.Clear();
        if (!TryGetMapCoordinates(surface, source, out var coordinates))
            return;

        // On the listener's final deck a great many openings cannot beat
        // another route. Delay their prefix search until a listener needs it.
        if (final)
            paths.PrepareExits(previous, budget);

        if (TryAudioCell(surface, coordinates.MapId, source, budget, out var centers))
        {
            var squared = budget * budget;
            foreach (var center in centers)
            {
                var distance = Vector2.DistanceSquared(center, source);
                if (distance <= squared)
                    AddPath(center, MathF.Sqrt(distance));
            }
            return;
        }

        _audioOpenings.Clear();
        _zOpeningCache.FindOpeningPortalsNear(coordinates.MapId, source, budget,
            _audioOpenings, _audioGrids, _map, _transform, TilDefMan, edgeOnly: false);
        foreach (var portal in _audioOpenings)
        {
            if (IsAudioOpening(portal.Center))
                AddPath(portal.Center, portal.Distance);
        }

        void AddPath(Vector2 position, float travel)
        {
            if (final)
                paths.AddExit(position, travel);
            else if (previous == null || previous.TryTravelTo(position, budget, out travel))
                paths.Add(position, travel);
        }
    }

    private bool IsAudioOpening(Vector2 center)
    {
        // A visual opening can still have a destroyable roof or another grid
        // over it. Do not invent openings in unallocated space off the map.
        var found = false;
        foreach (var grid in _audioGrids)
        {
            if (!_map.TryGetTileRef(grid.Owner, grid.Comp, center, out var tile))
                continue;
            if (!CMUZLevelOpeningCache.CanLookUpThrough(tile.Tile, TilDefMan))
                return false;
            found = true;
        }

        return found;
    }

    private TransformComponent AudioEye(EntityUid uid, TransformComponent body, out Vector2 offset)
    {
        _audioEyeQuery.TryComp(uid, out var eye);
        offset = eye?.Offset ?? Vector2.Zero;
        return eye?.Target is { } target && _zAudioXformQuery.TryComp(target, out var transform)
            ? transform
            : body;
    }
}
