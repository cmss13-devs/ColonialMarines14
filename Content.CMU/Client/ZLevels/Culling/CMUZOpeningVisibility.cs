using System.Numerics;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;

namespace Content.Client.CMU14.ZLevels.Culling;

/// <summary>
/// Filter complete opening geometry before allocating any lower-floor targets.
/// Work on this draw's scratch list. Tile, light and interaction queries still see
/// the original openings, including those outside the current camera.
/// </summary>
internal static class CMUZOpeningVisibility
{
    internal static void RemoveOffscreen(List<Box2> openings, Matrix3x2 worldToLocal, Vector2i size)
    {
        // The world AABB of a rotated viewport includes four offscreen triangles.
        // Keep the rasterization fringe and any opening that could touch the screen.
        if (size.X <= 0 || size.Y <= 0 || !(MathF.Abs(worldToLocal.GetDeterminant()) > 0f))
            return;

        var screen = new Box2(Vector2.Zero, size).Enlarged(2f);
        var kept = 0;
        for (var i = 0; i < openings.Count; i++)
        {
            var rect = worldToLocal.TransformBox(openings[i]);
            if (rect.Right < screen.Left || rect.Left > screen.Right ||
                rect.Top < screen.Bottom || rect.Bottom > screen.Top)
                continue;
            openings[kept++] = openings[i];
        }
        openings.RemoveRange(kept, openings.Count - kept);
    }

    internal static int RemoveOccluded(List<Box2> openings, Box2 view, MapId map, Vector2 eye,
        Vector2i size, OccluderSystem occluders, SharedTransformSystem transform)
    {
        // A fragmented shaft or a remote camera should never fund an unbounded
        // visibility search. Untested openings continue to draw.
        if (openings.Count is 0 or > 32 || !view.Contains(eye))
            return 0;

        var search = new Box2(eye, eye);
        foreach (var opening in openings)
            search = search.Union(opening);

        var range = Math.Min(16f, Math.Max(size.X, size.Y) / (float) EyeManager.PixelsPerMeter - 1f);
        if (range <= 0)
            return 0;

        var state = new WallQuery(openings, transform, map, eye, range * range);
        occluders.QueryAabb(ref state,
            static (ref WallQuery query, in ComponentTreeEntry<OccluderComponent> entry) => query.Check(entry),
            map, search.Intersect(view));
        return state.Tests;
    }

    private struct WallQuery(List<Box2> openings, SharedTransformSystem transform, MapId map,
        Vector2 eye, float maxDistanceSquared)
    {
        private int _visited;
        public int Tests;

        public bool Check(in ComponentTreeEntry<OccluderComponent> entry)
        {
            if (openings.Count == 0 || ++_visited > 192 || Tests >= 2048)
                return false;

            var wall = entry.Component;
            if (!wall.Enabled || wall.TreeUpdateQueued || !entry.Transform.Anchored ||
                entry.Transform.MapID != map || wall.Polygon.Length < 3)
                return true;

            var localEye = Vector2.Transform(eye, transform.GetInvWorldMatrix(entry.Transform));
            if (wall.LocalBounds.Enlarged(0.1f).Contains(localEye))
                return true;

            var matrix = transform.GetWorldMatrix(entry.Transform);
            var polygon = wall.Polygon;
            // Clyde indexes shared edges after normalizing the hull to clockwise.
            var clockwise = Cross(polygon[1] - polygon[0], polygon[2] - polygon[0]) < 0f;
            for (var i = 0; i < polygon.Length; i++)
            {
                if ((wall.OccludingEdges & (1 << i)) != 0)
                    continue;

                var next = (i + 1) % polygon.Length;
                var a = Vector2.Transform(polygon[clockwise ? i : polygon.Length - 1 - i], matrix) - eye;
                var b = Vector2.Transform(polygon[clockwise ? next : polygon.Length - 1 - next], matrix) - eye;
                // The hard field of view allows seeing the wall itself. Use only
                // an exposed back face, never the nearer surface of the wall.
                if (Cross(a, b) >= -0.001f || a.LengthSquared() > maxDistanceSquared ||
                    b.LengthSquared() > maxDistanceSquared)
                    continue;

                for (var j = openings.Count - 1; j >= 0; j--)
                {
                    if (Tests >= 2048)
                        return false;
                    Tests++;
                    if (BehindEdge(openings[j], eye, a, b))
                        openings.RemoveAt(j);
                }
                if (openings.Count == 0)
                    return false;
            }
            return true;
        }
    }

    // The shadow of a segment is the intersection of three half planes. Test
    // the entire rectangle against each plane, not just rays through its center.
    // Include a guard band for the depth texture's angular samples and edge bias.
    internal static bool BehindEdge(Box2 opening, Vector2 eye, Vector2 a, Vector2 b)
    {
        var center = opening.Center - eye;
        var half = opening.Size * 0.5f + new Vector2(0.1f + center.Length() * 0.012f);
        return Cross(a, center) < -Support(a, half) &&
               Cross(b, center) > Support(b, half) &&
               Cross(b - a, center - a) > Support(b - a, half);
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
    private static float Support(Vector2 edge, Vector2 half)
        => MathF.Abs(edge.X) * half.Y + MathF.Abs(edge.Y) * half.X;
}
