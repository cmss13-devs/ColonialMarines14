using System.Numerics;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Graphics.RSI;
using static Robust.Client.GameObjects.SpriteComponent;

namespace Content.Client.IconSmoothing;

public sealed partial class IconSmoothSystem
{
    private const string PackedPrefix = "CMUwall_";
    private static readonly DirectionOffset[] WallOffsets =
        [DirectionOffset.None, DirectionOffset.CounterClockwise, DirectionOffset.Flip, DirectionOffset.Clockwise];
    private readonly Dictionary<(RSI, string), Dictionary<int, (RSI.StateId Id, DirectionOffset Offset)>> _wallStates = new();
    private readonly Dictionary<string, RSI.StateId[]> _cornerStates = new();

    private bool CMUHasCorners(Entity<SpriteComponent?> sprite) =>
        _sprite.LayerMapTryGet(sprite, CornerLayers.SE, out _, false) &&
        _sprite.LayerMapTryGet(sprite, CornerLayers.NE, out _, false) &&
        _sprite.LayerMapTryGet(sprite, CornerLayers.NW, out _, false) &&
        _sprite.LayerMapTryGet(sprite, CornerLayers.SW, out _, false);

    // The stock renderer offsets the selected frame after computing its transform.
    // Moving SE to NE rotates the four pattern digits right by one and selects
    // the counter-clockwise frame. No pixels or sprite transforms are rotated here.
    internal static Dictionary<int, (RSI.StateId Id, DirectionOffset Offset)> CMUIndexWalls(RSI rsi, string stateBase)
    {
        var names = new Dictionary<int, (RSI.StateId, DirectionOffset)>();
        var prefix = PackedPrefix + stateBase + "_";
        foreach (var state in rsi)
        {
            var name = state.StateId.Name;
            if (name == null || name.Length != prefix.Length + 4 || !name.StartsWith(prefix, StringComparison.Ordinal) ||
                state.RsiDirections != RsiDirectionType.Dir4 || state.Delays.Length != 1 ||
                !int.TryParse(name.AsSpan(prefix.Length), out var pattern))
                continue;

            foreach (var offset in WallOffsets)
            {
                names.TryAdd(pattern, (state.StateId, offset));
                pattern = pattern % 10 * 1000 + pattern / 10;
            }
        }

        return names;
    }

    private static bool CMUPlainCorner(Layer layer, RSI rsi, DirectionOffset offset, bool visible) =>
        layer.ActualRsi == rsi && layer.Shader == null && layer.CopyToShaderParameters == null &&
        layer.Color == Color.White && layer.Scale == Vector2.One && layer.Rotation == Angle.Zero &&
        layer.Offset == Vector2.Zero && layer.DirOffset == offset && layer.Visible == visible;

    private void CMUApplyCorners(Entity<SpriteComponent> entity, IconSmoothComponent smooth, int se, int ne, int nw, int sw)
    {
        var sprite = entity.AsNullable();
        if (!_sprite.TryGetLayer(sprite, CornerLayers.SE, out var southEast, true) ||
            !_sprite.TryGetLayer(sprite, CornerLayers.NE, out var northEast, true) ||
            !_sprite.TryGetLayer(sprite, CornerLayers.NW, out var northWest, true) ||
            !_sprite.TryGetLayer(sprite, CornerLayers.SW, out var southWest, true))
            return;

        var packed = southEast.State.Name?.StartsWith(PackedPrefix, StringComparison.Ordinal) == true;
        if (smooth.Shader == null && !entity.Comp.GranularLayersRendering && entity.Comp.BaseRSI is { } rsi)
        {
            var key = (rsi, smooth.StateBase);
            if (!_wallStates.TryGetValue(key, out var states))
                _wallStates[key] = states = CMUIndexWalls(rsi, smooth.StateBase);

            if (states.TryGetValue(se * 1000 + ne * 100 + nw * 10 + sw, out var state) &&
                rsi.TryGetState(state.Id, out _) &&
                CMUPlainCorner(southEast, rsi, packed ? southEast.DirOffset : DirectionOffset.None, true) &&
                CMUPlainCorner(northEast, rsi, DirectionOffset.CounterClockwise, !packed) &&
                CMUPlainCorner(northWest, rsi, DirectionOffset.Flip, !packed) &&
                CMUPlainCorner(southWest, rsi, DirectionOffset.Clockwise, !packed))
            {
                _sprite.LayerSetRsiState(southEast, state.Id);
                _sprite.LayerSetDirOffset(southEast, state.Offset);
                if (!packed)
                {
                    _sprite.LayerSetVisible(northEast, false);
                    _sprite.LayerSetVisible(northWest, false);
                    _sprite.LayerSetVisible(southWest, false);
                }
                return;
            }
        }

        // A neighbour, art or shader change can make a previously packed sprite ineligible.
        if (packed)
        {
            _sprite.LayerSetDirOffset(southEast, DirectionOffset.None);
            _sprite.LayerSetVisible(northEast, true);
            _sprite.LayerSetVisible(northWest, true);
            _sprite.LayerSetVisible(southWest, true);
        }

        if (!_cornerStates.TryGetValue(smooth.StateBase, out var ids))
        {
            _cornerStates[smooth.StateBase] = ids = new RSI.StateId[8];
            for (var i = 0; i < ids.Length; i++)
                ids[i] = smooth.StateBase + i;
        }

        _sprite.LayerSetRsiState(northEast, ids[ne]);
        _sprite.LayerSetRsiState(southEast, ids[se]);
        _sprite.LayerSetRsiState(southWest, ids[sw]);
        _sprite.LayerSetRsiState(northWest, ids[nw]);
    }
}
