using System.Numerics;
using Content.Client.CMU14.ZLevels.Core;
using Content.Shared.CMU14.ZLevels.Core;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.ZLevels.Lighting;

public sealed partial class CMUZLevelProjectedLightingSystem
{
    // Both selection caches cover geometry only. An unchanged lamp can still
    // change color or energy, and shadows must still be checked.
    private readonly record struct OpeningGrid(EntityUid Grid, uint Revision, GameTick Modified,
        Matrix3x2 Matrix, float TileSize);

    private sealed class LightOpenings
    {
        public Vector2 Position;
        public float Radius;
        public int Limit;
        public long View;
        public readonly List<OpeningGrid> Grids = new();
        public readonly List<CMUZOpeningPortal> Portals = new();
    }

    private readonly Dictionary<(MapId Map, EntityUid Light), LightOpenings> _lightOpenings = new();
    private readonly List<LightOpenings> _openingPool = new();
    private readonly List<Box2> _selectionBounds = new();
    private readonly CMUZOpeningIndex _viewOpeningIndex = new();
    private long _selectionView;

    private void OnProjectionGridRemoved(GridRemovalEvent args) => ClearOpeningSelections();

    private void ClearOpeningSelections()
    {
        _lightOpenings.Clear();
        _openingWindows.Clear();
        _selectionBounds.Clear();
        _selectionView = 0;
    }

    private long OpeningViewVersion(bool currentView)
    {
        if (!currentView || !CanUseCurrentViewOpeningBoundsFilter())
            return 0;

        // The filter uses the real rectangles. A pan can keep the same outer
        // bounds while changing the holes inside them.
        if (_currentViewOpeningBounds.Count > 1024)
        {
            _selectionBounds.Clear();
            _viewOpeningIndex.Build(_currentViewOpeningBounds, _combinedCurrentViewOpeningBounds, false);
            return -1;
        }
        if (_selectionBounds.Count == _currentViewOpeningBounds.Count)
        {
            var same = true;
            for (var i = 0; i < _selectionBounds.Count; i++)
            {
                // Box2's == is approximate and can hide an edge crossing.
                if (_selectionBounds[i].Equals(_currentViewOpeningBounds[i]))
                    continue;
                same = false;
                break;
            }
            if (same)
                return _selectionView;
        }
        _selectionBounds.Clear();
        _selectionBounds.AddRange(_currentViewOpeningBounds);
        _viewOpeningIndex.Build(_selectionBounds, _combinedCurrentViewOpeningBounds);
        return ++_selectionView;
    }

    private OpeningGrid SnapshotOpeningGrid(Entity<MapGridComponent> grid)
        => new(grid.Owner, _zLevels.OpeningCache.GridRevision(grid.Owner), grid.Comp.LastTileModifiedTick,
            _transform.GetWorldMatrix(grid.Owner), grid.Comp.TileSize);

    private bool SameOpeningGrids(MapId map, SourceLight light, List<OpeningGrid> previous)
    {
        // A moving child grid can enter or leave the radius without a tile edit.
        // Keep the original grid order as it affects equal-distance selections.
        _openingGrids.Clear();
        var area = Box2.CenteredAround(light.WorldPosition, new Vector2(light.Radius * 2f));
        _map.FindGridsIntersecting(map, area, ref _openingGrids, approx: true, includeMap: true);
        if (previous.Count != _openingGrids.Count)
            return false;
        for (var i = 0; i < _openingGrids.Count; i++)
        {
            if (previous[i] != SnapshotOpeningGrid(_openingGrids[i]))
                return false;
        }
        return true;
    }

    internal List<CMUZOpeningPortal> SelectLightOpenings(MapId map, SourceLight light, long view, int limit)
    {
        var key = (map, light.Entity);
        var cacheable = view >= 0 && limit is > 0 and <= 8;
        LightOpenings? entry = null;
        if (cacheable && _lightOpenings.TryGetValue(key, out entry) &&
            entry.View == view && entry.Limit == limit &&
            entry.Position == light.WorldPosition && entry.Radius == light.Radius &&
            SameOpeningGrids(map, light, entry.Grids))
        {
            if (_diagnosticsEnabled)
                LastProjectedLightingDebugStats.OpeningSearchesReused++;
            return entry.Portals;
        }

        _tempOpenings.Clear();
        if (!cacheable || !TryOpeningWindow(map, light, view, limit))
            SearchOpenings(map, light.WorldPosition, light.Radius, view);
        CapTempOpeningsPerSource(limit);

        // Bound retained data even with uncapped settings or a stream of
        // short-lived muzzle flashes.
        if (!cacheable || _openingGrids.Count > 8)
            return _tempOpenings;
        if (entry == null)
        {
            if (_lightOpenings.Count == 512)
                _lightOpenings.Clear();
            if (_lightOpenings.Count == _openingPool.Count)
                _openingPool.Add(new LightOpenings());
            entry = _openingPool[_lightOpenings.Count];
            _lightOpenings.Add(key, entry);
        }
        entry.View = view;
        entry.Limit = limit;
        entry.Position = light.WorldPosition;
        entry.Radius = light.Radius;
        entry.Grids.Clear();
        foreach (var grid in _openingGrids)
            entry.Grids.Add(SnapshotOpeningGrid(grid));
        entry.Portals.Clear();
        entry.Portals.AddRange(_tempOpenings);
        return entry.Portals;
    }

    private void SearchOpenings(MapId map, Vector2 position, float radius, long view, int max = int.MaxValue)
    {
        _tempOpenings.Clear();
        FindOpeningsNearPosition(map, position, radius, _tempOpenings, max);
        var found = _tempOpenings.Count;
        if (view != 0 && found < max)
            FilterTempOpeningsToCurrentView();
        if (_diagnosticsEnabled)
        {
            LastProjectedLightingDebugStats.OpeningSearches++;
            LastProjectedLightingDebugStats.OpeningsFound += found;
            LastProjectedLightingDebugStats.OpeningsRejectedByCurrentView += found - _tempOpenings.Count;
        }
    }
}
