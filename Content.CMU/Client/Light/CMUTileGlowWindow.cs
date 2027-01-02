using System.Numerics;
using Content.Shared.Maps;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Client.Light;

/// <summary>
/// Cache a small window of emissive terrain in grid coordinates per viewport.
/// Live TileEmission entities are queried independently. Camera and grid motion
/// use the current transform even when the list of emitters is unchanged.
/// </summary>
internal sealed class CMUTileGlowWindow
{
    private sealed class Window
    {
        public EntityUid Grid;
        public GameTick Modified;
        public uint Revision;
        public Box2 Bounds;
        public readonly List<(Vector2i Tile, Box2 Rect, Color Color)> Lights = new();
    }

    private readonly List<Window> _windows = new(4);
    private int _next;
    internal int TilesExamined { get; private set; }

    internal void Collect(Entity<MapGridComponent> grid, Box2 bounds, in Matrix3x2 matrix,
        CMUAmbientLightFrame frame, ITileDefinitionManager definitions, SharedMapSystem maps,
        EntityLookupSystem lookup, uint revision)
    {
        TilesExamined = 0;
        Window? window = null;
        foreach (var existing in _windows)
        {
            if (existing.Grid == grid.Owner)
            {
                window = existing;
                break;
            }
        }

        if (window == null || window.Modified != grid.Comp.LastTileModifiedTick ||
            window.Revision != revision || !window.Bounds.Contains(bounds))
        {
            if (window == null)
            {
                if (_windows.Count < 4)
                    _windows.Add(window = new Window());
                else
                    window = _windows[_next++ & 3];
            }

            window.Grid = grid.Owner;
            window.Modified = grid.Comp.LastTileModifiedTick;
            window.Revision = revision;
            window.Bounds = bounds.Enlarged(3f);
            window.Lights.Clear();
            var tiles = maps.GetLocalTilesIntersecting(grid.Owner, grid.Comp, window.Bounds);
            while (tiles.MoveNext(out var tile))
            {
                TilesExamined++;
                if (!definitions.TryGetDefinition(tile.Tile.TypeId, out var def) ||
                    def is not ContentTileDefinition { CMUEmission: { } emission })
                    continue;
                var box = lookup.GetLocalBounds(tile.GridIndices, grid.Comp.TileSize);
                window.Lights.Add((tile.GridIndices, box.Enlarged(emission.Range), emission.Color));
            }
        }

        // Match TilesEnumerator's floor-inclusive, ceiling-exclusive bounds.
        // Don't emit light from the prefetch border.
        var left = MathF.Floor(bounds.Left);
        var bottom = MathF.Floor(bounds.Bottom);
        var right = MathF.Ceiling(bounds.Right);
        var top = MathF.Ceiling(bounds.Top);
        foreach (var (tile, rect, color) in window.Lights)
        {
            if (tile.X >= left && tile.X < right && tile.Y >= bottom && tile.Y < top)
                frame.Emission(matrix, rect, color);
        }
    }
}
