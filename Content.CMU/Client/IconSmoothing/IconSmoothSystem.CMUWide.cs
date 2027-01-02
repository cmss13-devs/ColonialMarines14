using Content.Shared.CMU14.IconSmoothing;
using Robust.Shared.Map.Components;

// ReSharper disable CheckNamespace
namespace Content.Client.IconSmoothing;

/// <summary>
///     One-piece double doors cover two tiles but are anchored on one, so walls only saw them on that
///     tile and didn't join up with the other half. These let a wall find a wide entity on any tile it
///     covers.
/// </summary>
public sealed partial class IconSmoothSystem
{
    private static readonly Angle[] CMUCardinalAngles =
    {
        Angle.Zero, Angle.FromDegrees(90), Angle.FromDegrees(180), Angle.FromDegrees(270),
    };

    /// <summary>
    ///     The grid tile <paramref name="offset"/> lands on for an entity anchored on
    ///     <paramref name="origin"/> with <paramref name="rotation"/>.
    /// </summary>
    private static Vector2i CMUCoveredTile(Vector2i origin, Vector2i offset, Angle rotation)
    {
        var turned = rotation.RotateVec(new System.Numerics.Vector2(offset.X, offset.Y));
        return origin + new Vector2i((int) MathF.Round(turned.X), (int) MathF.Round(turned.Y));
    }

    /// <summary>
    ///     Whether a wide entity anchored elsewhere covers <paramref name="tile"/> and smooths with
    ///     <paramref name="uid"/>.
    /// </summary>
    private bool CMUWideMatches(EntityUid uid, IconSmoothComponent smooth, EntityUid gridUid, MapGridComponent grid, Vector2i tile)
    {
        var cmSmooth = _cmIconSmoothQuery.TryComp(uid, out var cmComponent) && cmComponent.Smooth;
        foreach (var angle in CMUCardinalAngles)
        {
            // Wherever a wide entity could be anchored for one of its offsets to land here.
            var near = _mapSystem.GetAnchoredEntities(gridUid, grid, CMUCoveredTile(tile, new Vector2i(0, -1), angle));
            while (near.MoveNext(out var entity))
            {
                if (entity == uid ||
                    !TryComp(entity, out CMUWideIconSmoothComponent? wide) ||
                    !_iconSmoothQuery.TryComp(entity, out var other) ||
                    !other.Enabled ||
                    !(other.SmoothKey == smooth.SmoothKey ||
                      smooth.AdditionalKeys.Contains(other.SmoothKey) ||
                      cmSmooth && _cmIconSmoothQuery.HasComp(entity)))
                {
                    continue;
                }

                var xform = Transform(entity.Value);
                var origin = _mapSystem.TileIndicesFor(gridUid, grid, xform.Coordinates);
                foreach (var offset in wide.Offsets)
                {
                    if (CMUCoveredTile(origin, offset, xform.LocalRotation) == tile)
                        return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    ///     A wide entity that moved also changes what's next to the other tiles it covers.
    /// </summary>
    private void CMUDirtyWideNeighbours(EntityUid uid, EntityUid gridUid, MapGridComponent grid, Vector2i pos, TransformComponent xform)
    {
        if (!TryComp(uid, out CMUWideIconSmoothComponent? wide))
            return;

        foreach (var offset in wide.Offsets)
        {
            var covered = CMUCoveredTile(pos, offset, xform.LocalRotation);
            for (var x = -1; x <= 1; x++)
            for (var y = -1; y <= 1; y++)
            {
                if (x != 0 || y != 0)
                    DirtyEntities(_mapSystem.GetAnchoredEntities(gridUid, grid, covered + new Vector2i(x, y)));
            }
        }
    }
}
