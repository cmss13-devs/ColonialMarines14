using System.Numerics;
using Robust.Shared.Map;

namespace Content.Server.CMU14.ZLevels.Core;

public sealed partial class CMUZLevelsSystem
{
    // Nearby shots share validated aperture centres. Cache only the single
    // surface grid case. A moving overlay or a child grid always takes the
    // full overlapping-grid test for the original search circle.
    private const int AudioCellSize = 8;
    private const int MaxAudioCells = 128;
    private const int MaxCachedAudioRange = 32;
    private readonly record struct AudioCellKey(EntityUid Map, Vector2i Cell, int Radius);

    private sealed class AudioCell
    {
        public GridStamp Stamp;
        public Matrix3x2 Transform;
        public readonly List<Vector2> Centers = new();
    }

    private readonly Dictionary<AudioCellKey, AudioCell> _audioCells = new();
    private readonly Queue<AudioCellKey> _audioCellOrder = new();

    private void ClearAudioCells()
    {
        _audioCells.Clear();
        _audioCellOrder.Clear();
    }

    private bool TryAudioCell(EntityUid surface, MapId map, Vector2 source, float budget, out List<Vector2> centers)
    {
        centers = default!;
        if (budget > MaxCachedAudioRange)
            return false;

        var cell = new Vector2i((int) MathF.Floor(source.X / AudioCellSize), (int) MathF.Floor(source.Y / AudioCellSize));
        var center = (Vector2) cell * AudioCellSize + new Vector2(AudioCellSize / 2f);
        var radius = (int) MathF.Ceiling(budget / 4f) * 4;
        var coverage = radius + AudioCellSize * 0.71f;
        _audioGrids.Clear();
        _map.FindGridsIntersecting(map, Box2.CenteredAround(center, new Vector2(2 * coverage)),
            ref _audioGrids, approx: true, includeMap: true);
        if (_audioGrids.Count != 1 || _audioGrids[0].Owner != surface)
            return false;

        var key = new AudioCellKey(surface, cell, radius);
        var stamp = GetProbeStamp(_audioGrids[0]);
        var matrix = _transform.GetWorldMatrix(surface);
        if (_audioCells.TryGetValue(key, out var entry))
        {
            if (entry.Stamp == stamp && entry.Transform == matrix)
            {
                centers = entry.Centers;
                return true;
            }
        }
        else
        {
            if (_audioCells.Count >= MaxAudioCells)
            {
                var oldest = _audioCellOrder.Dequeue();
                entry = _audioCells[oldest];
                _audioCells.Remove(oldest);
            }
            else
                entry = new AudioCell();
            _audioCells.Add(key, entry);
            _audioCellOrder.Enqueue(key);
        }

        // Same-tick edits increment GridRevision even when LastTileModifiedTick
        // doesn't change. Never retain a source distance or a listener decision.
        entry.Stamp = stamp;
        entry.Transform = matrix;
        centers = entry.Centers;
        centers.Clear();
        _audioOpenings.Clear();
        _zOpeningCache.FindOpeningPortalsNear(map, center, coverage,
            _audioOpenings, _audioGrids, _map, _transform, TilDefMan, edgeOnly: false);
        foreach (var portal in _audioOpenings)
        {
            if (IsAudioOpening(portal.Center))
                centers.Add(portal.Center);
        }
        return true;
    }
}
