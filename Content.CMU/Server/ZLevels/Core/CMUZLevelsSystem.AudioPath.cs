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
    private readonly record struct AudioExit(EntityUid Map, Vector2 Position);

    private readonly List<CMUZOpeningPortal> _audioOpenings = new();
    private readonly List<Entity<MapGridComponent>> _audioGrids = new();
    private readonly List<AudioDeck> _audioDecks = new();
    private readonly List<AudioListener> _audioListeners = new();
    private readonly CMUAudioPaths _audioPathsA = new();
    private readonly CMUAudioPaths _audioPathsB = new();
    private readonly Dictionary<AudioExit, (float Remaining, Filter Audience)> _audioExits = new();

    private void FindAudioRoutes(EntityUid map, Vector2 source, float range, EntityUid? excluded)
    {
        _audioExits.Clear();
        if (!float.IsFinite(range) || range < AudioDeckHeight)
            return;

        FindAudioRoutesInDirection(map, source, range, excluded, -1);
        FindAudioRoutesInDirection(map, source, range, excluded, 1);
        _audioListeners.Clear();
    }

    private void FindAudioRoutesInDirection(EntityUid map, Vector2 source, float range, EntityUid? excluded, int step)
    {
        // Sound range and connected floors determine reach. The camera's render
        // depth has no bearing on this path.
        _audioDecks.Clear();
        Entity<CMUZLevelMapComponent?> current = map;
        for (var budget = range - AudioDeckHeight; budget >= 0 && TryMapOffset(current, step, out var next);
             budget -= AudioDeckHeight)
        {
            var surface = step > 0 ? next.Value.Owner : current.Owner;
            _audioDecks.Add(new AudioDeck(surface, next.Value.Owner, budget));
            current = (next.Value.Owner, next.Value.Comp);
        }

        if (_audioDecks.Count == 0)
            return;

        // A straight line is the lower bound on every path. Don't search any
        // openings if no listener on this side can possibly hear the source.
        _audioListeners.Clear();
        var last = -1;
        var actors = EntityQueryEnumerator<ActorComponent, TransformComponent>();
        while (actors.MoveNext(out var uid, out var actor, out var xform))
        {
            if (excluded == uid)
                continue;

            var eye = AudioEye(uid, xform, out var offset);
            for (var i = 0; i < _audioDecks.Count; i++)
            {
                var deck = _audioDecks[i];
                if (eye.MapUid != deck.Target)
                    continue;

                var listener = _transform.GetWorldPosition(eye) + offset;
                if (Vector2.Distance(source, listener) <= deck.HorizontalRange)
                {
                    _audioListeners.Add(new AudioListener(i, listener, actor.PlayerSession));
                    last = Math.Max(last, i);
                }
                break;
            }
        }

        var previous = _audioPathsA;
        var paths = _audioPathsB;
        for (var i = 0; i <= last; i++)
        {
            var deck = _audioDecks[i];
            CollectAudioPaths(deck.Surface, source, deck.HorizontalRange, i == 0 ? null : previous, paths);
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
                    group = (deck.HorizontalRange - exit.Travel, Filter.Empty());
                    _audioExits.Add(key, group);
                }
                group.Audience.AddPlayer(listener.Session);
            }

            (previous, paths) = (paths, previous);
        }
    }

    internal void CollectAudioPaths(EntityUid surface, Vector2 source, float budget,
        CMUAudioPaths? previous, CMUAudioPaths paths)
    {
        paths.Clear();
        if (!TryGetMapCoordinates(surface, source, out var coordinates))
            return;

        // Every candidate within range of a previous opening must also be
        // within this circle about the original source. Query each deck once.
        _audioOpenings.Clear();
        _zOpeningCache.FindOpeningPortalsNear(coordinates.MapId, source, budget,
            _audioOpenings, _audioGrids, _map, _transform, TilDefMan, edgeOnly: false);
        foreach (var portal in _audioOpenings)
        {
            if (!IsAudioOpening(portal.Center))
                continue;

            var travel = portal.Distance;
            if (previous == null || previous.TryTravelTo(portal.Center, budget, out travel))
                paths.Add(portal.Center, travel);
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
        TryComp<EyeComponent>(uid, out var eye);
        offset = eye?.Offset ?? Vector2.Zero;
        return eye?.Target is { } target && _zAudioXformQuery.TryComp(target, out var transform)
            ? transform
            : body;
    }
}
