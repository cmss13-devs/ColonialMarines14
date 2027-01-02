using System.Numerics;
using Content.Shared.CMU14.ZLevels.Core;
using Robust.Shared.Audio;
using Robust.Shared.Map.Components;

namespace Content.Server.CMU14.ZLevels.Core;

public sealed partial class CMUZLevelsSystem
{
    // Use the same vertical separation as cross-deck projectile travel.
    internal const float AudioDeckHeight = 3f;
    private readonly List<CMUZOpeningPortal> _audioOpenings = new();
    private readonly List<Entity<MapGridComponent>> _audioGrids = new();

    internal bool TryAdvanceAudioPath(EntityUid surface, ref Vector2 position, ref AudioParams parameters)
    {
        var remaining = parameters.MaxDistance - AudioDeckHeight;
        if (remaining <= 0 || !TryGetMapCoordinates(surface, position, out var coordinates))
            return false;

        // The map itself might not be a grid. Require an actual aperture in
        // the upper deck, and check for a second grid covering that aperture.
        _audioOpenings.Clear();
        _zOpeningCache.FindOpeningPortalsNear(coordinates.MapId, position,
            MathF.Min(CrossZAudioOpeningRadius, remaining), _audioOpenings, _audioGrids,
            _map, _transform, TilDefMan, edgeOnly: false);

        var nearest = remaining;
        var next = position;
        foreach (var portal in _audioOpenings)
        {
            if (portal.Distance >= nearest || !IsAudioOpening(portal.Center))
                continue;

            nearest = portal.Distance;
            next = portal.Center;
        }

        if (nearest >= remaining)
            return false;

        // Both the audience filter and the stock client's cutoff now see
        // just the range left for the next opening or the listener's eye.
        position = next;
        parameters = parameters.WithMaxDistance(remaining - nearest);
        return true;
    }

    private bool IsAudioOpening(Vector2 center)
    {
        foreach (var grid in _audioGrids)
        {
            if (_map.TryGetTileRef(grid.Owner, grid.Comp, center, out var tile) &&
                !CMUZLevelOpeningCache.CanLookUpThrough(tile.Tile, TilDefMan))
                return false;
        }

        return true;
    }
}
