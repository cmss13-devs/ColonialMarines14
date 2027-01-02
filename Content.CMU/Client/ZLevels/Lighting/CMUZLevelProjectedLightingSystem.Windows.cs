using System.Numerics;
using Content.Shared.CMU14.ZLevels.Core;
using Robust.Shared.Map;

namespace Content.Client.CMU14.ZLevels.Lighting;

public sealed partial class CMUZLevelProjectedLightingSystem
{
    // A moving lamp changes its exact nearest tiles on every step. Share the
    // ordered set it can choose from with other lamps and flashes in the cell.
    private readonly record struct WindowKey(MapId Map, Vector2 Center, float Radius);

    private sealed class OpeningWindow
    {
        public WindowKey Key;
        public long View;
        public bool Ready;
        public uint? RejectedFrame;
        public readonly List<OpeningGrid> Grids = new();
        public readonly List<CMUZOpeningPortal> Portals = new();
        public readonly List<CMUZOpeningPortal> Near = new();
    }

    private readonly Dictionary<WindowKey, OpeningWindow> _openingWindows = new();
    private readonly List<OpeningWindow> _windowPool = new();
    private int _nextWindow;

    private bool TryOpeningWindow(MapId map, SourceLight light, long view, int limit)
    {
        const int capacity = 64;
        const int maxTiles = 1024;
        var p = light.WorldPosition;
        if (!(light.Radius is >= 4f and <= 16f && MathF.Abs(p.X) <= 65536f && MathF.Abs(p.Y) <= 65536f))
            return false;

        // At most sqrt(8) from the rounded center. Three extra meters cover
        // the whole light, including a margin for world-coordinate rounding.
        var center = new Vector2(MathF.Round(p.X / 4), MathF.Round(p.Y / 4)) * 4;
        var key = new WindowKey(map, center, MathF.Ceiling(light.Radius));
        if (!_openingWindows.TryGetValue(key, out var window))
        {
            // First sighting only reserves a slot. Isolated, stationary lamps
            // already have their own cache and never pay for a wider search.
            var slot = _openingWindows.Count;
            if (slot == capacity)
            {
                slot = _nextWindow;
                _nextWindow = (_nextWindow + 1) % capacity;
                _openingWindows.Remove(_windowPool[slot].Key);
            }
            if (slot == _windowPool.Count)
                _windowPool.Add(new OpeningWindow());
            window = _windowPool[slot];
            window.Key = key;
            window.Ready = false;
            window.RejectedFrame = null;
            _openingWindows.Add(key, window);
            return false;
        }

        // If a wider query is too large or picks up another deck, pay for
        // that probe at most once this frame. Individual searches still run.
        if (window.RejectedFrame == _timing.CurFrame)
            return false;

        var hit = window.Ready && window.View == view;
        if (!hit)
        {
            window.Ready = false;
            SearchOpenings(map, center, key.Radius + 3f, view, maxTiles + 1);
            if (_tempOpenings.Count > maxTiles || _openingGrids.Count > 8)
            {
                window.RejectedFrame = _timing.CurFrame;
                return false;
            }

            window.Grids.Clear();
            foreach (var grid in _openingGrids)
                window.Grids.Add(SnapshotOpeningGrid(grid));
            window.Portals.Clear();
            window.Portals.AddRange(_tempOpenings);
            window.Near.Clear();
            if (window.Portals.Count > 64)
            {
                foreach (var portal in window.Portals)
                {
                    if (portal.Distance <= 5.5f)
                        window.Near.Add(portal);
                }
            }
            window.View = view;
            window.Ready = true;
        }

        // Empty tiles beyond the edge of a child grid can be openings. A
        // larger query is equivalent only for the same ordered grid set.
        if (!SameOpeningGrids(map, light, window.Grids))
        {
            if (!hit)
                window.RejectedFrame = _timing.CurFrame;
            window.Ready = false;
            return false;
        }

        if (hit && _diagnosticsEnabled)
            LastProjectedLightingDebugStats.OpeningWindowHits++;

        // Every tile within 2.5 m is in the 5.5 m subset. If the nearest K
        // and the cutoff are unambiguous, farther tiles cannot affect them.
        if (limit < _nearestOpenings.Length && window.Near.Count > limit)
        {
            CollectInRadius(window.Near, p, 2.5f);
            if (_tempOpenings.Count > limit && TryKeepUniqueNearest(_tempOpenings, limit, _nearestOpenings))
            {
                if (_diagnosticsEnabled)
                    LastProjectedLightingDebugStats.NearbySelections++;
                return true;
            }
        }

        // Filtering a superset in discovery order also preserves List.Sort's
        // tie behavior and unsorted small selections. Always recompute distance.
        CollectInRadius(window.Portals, p, light.Radius);
        return true;
    }

    private void CollectInRadius(List<CMUZOpeningPortal> portals, Vector2 position, float radius)
    {
        _tempOpenings.Clear();
        var squared = radius * radius;
        foreach (var portal in portals)
        {
            var distance = Vector2.DistanceSquared(position, portal.Center);
            if (distance <= squared)
                _tempOpenings.Add(portal with { Distance = MathF.Sqrt(distance) });
        }
    }
}
