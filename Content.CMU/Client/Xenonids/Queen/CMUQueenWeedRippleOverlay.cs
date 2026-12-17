using System.Numerics;
using Content.Shared._RMC14.Mobs;
using Content.Shared._RMC14.Xenonids;
using Content.Shared.CMU14.Xenonids.Queen;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Xenonids.Queen;

/// <summary>
/// Renders CMSS13-style Weed Ripple visuals: purple dashed perimeter with inward corner chevrons
/// (always visible to xenonids/xeno-HUD observers, revealed to others in the final 0.5s),
/// bright green center target reticle during the telegraph, an expanding shockwave ring on detonation,
/// and a subtle dark-purple tint over lingering churned weeds.
/// </summary>
public sealed partial class CMUQueenWeedRippleOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> UnshadedShader = "unshaded";
    private static readonly TimeSpan MarinePerimeterRevealLeadTime = TimeSpan.FromSeconds(0.5);

    // CMSS13 PR #13511 purple queen telegraph palette (aliens.dm)
    private static readonly Color PurpleOuter = Color.FromHex("#4C266D").WithAlpha(0.95f);
    private static readonly Color PurpleMid = Color.FromHex("#8651AC");
    private static readonly Color PurpleCore = Color.FromHex("#B176FF");
    private static readonly Color LingeringFillBase = Color.FromHex("#5B2A86");
    private static readonly Color LingeringEdgeBase = Color.FromHex("#9D65D0");

    // Bright green center target reticle palette
    private static readonly Color GreenOuter = Color.FromHex("#004D1C").WithAlpha(0.95f);
    private static readonly Color GreenMid = Color.FromHex("#00B944");
    private static readonly Color GreenCore = Color.FromHex("#4BFF88");

    private const float Pixel = 1f / 32f;
    private const float EdgeInset = 2f * Pixel;
    private const int RingSegments = 48;
    private static readonly float[] DotOffsets = [0.125f, 0.375f, 0.625f, 0.875f];

    [Dependency] private IEntityManager _entity = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly SharedTransformSystem _transform;
    private readonly ShaderInstance _shader;

    private readonly HashSet<Vector2i> _affectedSet = new();
    private readonly Vector2[] _ringStrip = new Vector2[(RingSegments + 1) * 2];

    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    public CMUQueenWeedRippleOverlay()
    {
        IoCManager.InjectDependencies(this);

        _transform = _entity.System<SharedTransformSystem>();
        _shader = _prototypes.Index(UnshadedShader).Instance();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var curTime = _timing.CurTime;
        var handle = args.WorldHandle;
        var local = _players.LocalEntity;
        var seesFullTelegraph = _entity.HasComponent<XenoComponent>(local) ||
                                _entity.HasComponent<CMGhostXenoHudComponent>(local);

        var ripples = _entity.AllEntityQueryEnumerator<CMUQueenWeedRippleTelegraphComponent, TransformComponent>();
        while (ripples.MoveNext(out _, out var ripple, out var xform))
        {
            if (xform.MapID != args.MapId || xform.GridUid is not { } gridUid)
                continue;

            handle.SetTransform(_transform.GetWorldMatrix(gridUid));

            if (curTime < ripple.ResolvesAt)
            {
                if (seesFullTelegraph || ripple.ResolvesAt - curTime <= MarinePerimeterRevealLeadTime)
                {
                    handle.UseShader(_shader);
                    DrawTelegraph(handle, ripple, curTime);
                    handle.UseShader(null);
                }
            }
            else
            {
                if (curTime < ripple.LingeringExpiresAt)
                    DrawLingeringWeeds(handle, ripple, curTime);

                if (curTime < ripple.VisualExpiresAt)
                    DrawShockwaveRing(handle, ripple, curTime);
            }
        }

        handle.SetTransform(Matrix3x2.Identity);
    }

    private void DrawTelegraph(DrawingHandleWorld handle, CMUQueenWeedRippleTelegraphComponent ripple, TimeSpan curTime)
    {
        if (ripple.AffectedTiles.Count == 0)
            return;

        _affectedSet.Clear();
        foreach (var tile in ripple.AffectedTiles)
            _affectedSet.Add(tile);

        foreach (var tile in _affectedSet)
        {
            var topExposed = !_affectedSet.Contains(tile + new Vector2i(0, 1));
            var bottomExposed = !_affectedSet.Contains(tile + new Vector2i(0, -1));
            var rightExposed = !_affectedSet.Contains(tile + new Vector2i(1, 0));
            var leftExposed = !_affectedSet.Contains(tile + new Vector2i(-1, 0));

            if (topExposed)
                DrawHorizontalEdge(handle, tile.X, tile.Y + 1f - EdgeInset);

            if (bottomExposed)
                DrawHorizontalEdge(handle, tile.X, tile.Y + EdgeInset);

            if (rightExposed)
                DrawVerticalEdge(handle, tile.X + 1f - EdgeInset, tile.Y);

            if (leftExposed)
                DrawVerticalEdge(handle, tile.X + EdgeInset, tile.Y);

            // Outer corners get inward-pointing purple corner chevrons/arrows.
            if (topExposed && rightExposed)
                DrawCornerChevron(handle, tile.X + 1f - EdgeInset, tile.Y + 1f - EdgeInset, -1, -1);
            if (topExposed && leftExposed)
                DrawCornerChevron(handle, tile.X + EdgeInset, tile.Y + 1f - EdgeInset, 1, -1);
            if (bottomExposed && rightExposed)
                DrawCornerChevron(handle, tile.X + 1f - EdgeInset, tile.Y + EdgeInset, -1, 1);
            if (bottomExposed && leftExposed)
                DrawCornerChevron(handle, tile.X + EdgeInset, tile.Y + EdgeInset, 1, 1);

            // Inner (concave) corners around walls/obstacles.
            if (!topExposed && !rightExposed && !_affectedSet.Contains(tile + new Vector2i(1, 1)))
                DrawPurpleDot(handle, tile.X + 1f - EdgeInset, tile.Y + 1f - EdgeInset, 2f * Pixel, 2f * Pixel);
            if (!topExposed && !leftExposed && !_affectedSet.Contains(tile + new Vector2i(-1, 1)))
                DrawPurpleDot(handle, tile.X + EdgeInset, tile.Y + 1f - EdgeInset, 2f * Pixel, 2f * Pixel);
            if (!bottomExposed && !rightExposed && !_affectedSet.Contains(tile + new Vector2i(1, -1)))
                DrawPurpleDot(handle, tile.X + 1f - EdgeInset, tile.Y + EdgeInset, 2f * Pixel, 2f * Pixel);
            if (!bottomExposed && !leftExposed && !_affectedSet.Contains(tile + new Vector2i(-1, -1)))
                DrawPurpleDot(handle, tile.X + EdgeInset, tile.Y + EdgeInset, 2f * Pixel, 2f * Pixel);
        }

        // Bright green segmented square reticle on the center starting tile (hidden if center weeds were cleared).
        if (_affectedSet.Contains(ripple.CenterTile))
            DrawCenterReticle(handle, ripple.CenterTile, curTime);
    }

    private void DrawLingeringWeeds(DrawingHandleWorld handle, CMUQueenWeedRippleTelegraphComponent ripple, TimeSpan curTime)
    {
        if (ripple.AffectedTiles.Count == 0)
            return;

        var total = (ripple.LingeringExpiresAt - ripple.ResolvesAt).TotalSeconds;
        if (total <= 0)
            return;

        var remainingFraction = Math.Clamp((float) ((ripple.LingeringExpiresAt - curTime).TotalSeconds / total), 0f, 1f);
        var pulse = 0.85f + 0.15f * MathF.Sin((float) curTime.TotalSeconds * 5f);
        var fillColor = LingeringFillBase.WithAlpha(0.18f * remainingFraction * pulse);
        var edgeColor = LingeringEdgeBase.WithAlpha(0.35f * remainingFraction * pulse);

        _affectedSet.Clear();
        foreach (var tile in ripple.AffectedTiles)
            _affectedSet.Add(tile);

        foreach (var tile in _affectedSet)
        {
            handle.DrawRect(new Box2(tile.X, tile.Y, tile.X + 1f, tile.Y + 1f), fillColor);

            if (!_affectedSet.Contains(tile + new Vector2i(0, 1)))
                handle.DrawRect(new Box2(tile.X, tile.Y + 1f - 2f * Pixel, tile.X + 1f, tile.Y + 1f), edgeColor);
            if (!_affectedSet.Contains(tile + new Vector2i(0, -1)))
                handle.DrawRect(new Box2(tile.X, tile.Y, tile.X + 1f, tile.Y + 2f * Pixel), edgeColor);
            if (!_affectedSet.Contains(tile + new Vector2i(1, 0)))
                handle.DrawRect(new Box2(tile.X + 1f - 2f * Pixel, tile.Y, tile.X + 1f, tile.Y + 1f), edgeColor);
            if (!_affectedSet.Contains(tile + new Vector2i(-1, 0)))
                handle.DrawRect(new Box2(tile.X, tile.Y, tile.X + 2f * Pixel, tile.Y + 1f), edgeColor);
        }
    }

    private void DrawShockwaveRing(DrawingHandleWorld handle, CMUQueenWeedRippleTelegraphComponent ripple, TimeSpan curTime)
    {
        if (ripple.AffectedTiles.Count == 0)
            return;

        var total = (ripple.VisualExpiresAt - ripple.ResolvesAt).TotalSeconds;
        if (total <= 0)
            return;

        var progress = Math.Clamp((float) ((curTime - ripple.ResolvesAt).TotalSeconds / total), 0f, 1f);
        var eased = 1f - (1f - progress) * (1f - progress); // Quadratic ease-out
        var maxRadius = (ripple.IsHiveWeeds ? 3.5f : 2.5f) + 0.45f;
        var outerRadius = MathHelper.Lerp(0.45f, maxRadius, eased);
        var ringThickness = MathHelper.Lerp(0.42f, 0.22f, progress);
        var innerRadius = MathF.Max(0.05f, outerRadius - ringThickness);
        var center = new Vector2(ripple.ImpactTile.X + 0.5f, ripple.ImpactTile.Y + 0.5f);

        var outerAlpha = (1f - progress) * 0.34f;
        var innerAlpha = (1f - progress) * 0.22f;

        // Soft translucent dark shockwave body
        FillRing(handle, center, innerRadius, outerRadius, new Color(0.18f, 0.20f, 0.24f, outerAlpha));
        // Crisp leading-edge highlight rim
        FillRing(handle, center, MathF.Max(innerRadius, outerRadius - 3f * Pixel), outerRadius, new Color(0.75f, 0.80f, 0.85f, innerAlpha));
    }

    private void FillRing(DrawingHandleWorld handle, Vector2 center, float innerRadius, float outerRadius, Color color)
    {
        for (var i = 0; i <= RingSegments; i++)
        {
            var angle = i * MathF.Tau / RingSegments;
            var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            _ringStrip[i * 2] = center + dir * innerRadius;
            _ringStrip[i * 2 + 1] = center + dir * outerRadius;
        }

        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleStrip, _ringStrip, color);
    }

    private static void DrawHorizontalEdge(DrawingHandleWorld handle, float tileX, float edgeY)
    {
        foreach (var offset in DotOffsets)
            DrawPurpleDot(handle, tileX + offset, edgeY, 2f * Pixel, 1.5f * Pixel);
    }

    private static void DrawVerticalEdge(DrawingHandleWorld handle, float edgeX, float tileY)
    {
        foreach (var offset in DotOffsets)
            DrawPurpleDot(handle, edgeX, tileY + offset, 1.5f * Pixel, 2f * Pixel);
    }

    private static void DrawCornerChevron(DrawingHandleWorld handle, float cornerX, float cornerY, int inwardX, int inwardY)
    {
        // Corner vertex + inward diagonal arrow steps (matches CMSS13 purple perimeter corner arrows).
        for (var step = 0; step < 4; step++)
        {
            var x = cornerX + inwardX * step * 1.5f * Pixel;
            var y = cornerY + inwardY * step * 1.5f * Pixel;
            DrawPurpleDot(handle, x, y, 1.75f * Pixel, 1.75f * Pixel);
        }

        // Short arms along both edges right next to the corner.
        DrawPurpleDot(handle, cornerX + inwardX * 3f * Pixel, cornerY, 1.5f * Pixel, 1.5f * Pixel);
        DrawPurpleDot(handle, cornerX, cornerY + inwardY * 3f * Pixel, 1.5f * Pixel, 1.5f * Pixel);
    }

    private static void DrawCenterReticle(DrawingHandleWorld handle, Vector2i centerTile, TimeSpan curTime)
    {
        var pulse = MathF.Sin((float) curTime.TotalSeconds * 10f) * Pixel;
        var minX = centerTile.X - 4f * Pixel - pulse;
        var maxX = centerTile.X + 1f + 4f * Pixel + pulse;
        var minY = centerTile.Y - 4f * Pixel - pulse;
        var maxY = centerTile.Y + 1f + 4f * Pixel + pulse;

        var armLen = 11f * Pixel;
        var thickness = 2.5f * Pixel;
        var border = 1f * Pixel;

        // Top-left bracket
        DrawReticleSegment(handle, minX, maxY - thickness, minX + armLen, maxY, border);
        DrawReticleSegment(handle, minX, maxY - armLen, minX + thickness, maxY, border);

        // Top-right bracket
        DrawReticleSegment(handle, maxX - armLen, maxY - thickness, maxX, maxY, border);
        DrawReticleSegment(handle, maxX - thickness, maxY - armLen, maxX, maxY, border);

        // Bottom-left bracket
        DrawReticleSegment(handle, minX, minY, minX + armLen, minY + thickness, border);
        DrawReticleSegment(handle, minX, minY, minX + thickness, minY + armLen, border);

        // Bottom-right bracket
        DrawReticleSegment(handle, maxX - armLen, minY, maxX, minY + thickness, border);
        DrawReticleSegment(handle, maxX - thickness, minY, maxX, minY + armLen, border);

        // Inner small green corner ticks (matching the double-bracket reticle in CMSS13).
        var innerMinX = centerTile.X + 3f * Pixel;
        var innerMaxX = centerTile.X + 1f - 3f * Pixel;
        var innerMinY = centerTile.Y + 3f * Pixel;
        var innerMaxY = centerTile.Y + 1f - 3f * Pixel;
        var tickLen = 6f * Pixel;
        var tickThick = 1.5f * Pixel;

        DrawReticleSegment(handle, innerMinX, innerMaxY - tickThick, innerMinX + tickLen, innerMaxY, 0.5f * Pixel);
        DrawReticleSegment(handle, innerMinX, innerMaxY - tickLen, innerMinX + tickThick, innerMaxY, 0.5f * Pixel);

        DrawReticleSegment(handle, innerMaxX - tickLen, innerMaxY - tickThick, innerMaxX, innerMaxY, 0.5f * Pixel);
        DrawReticleSegment(handle, innerMaxX - tickThick, innerMaxY - tickLen, innerMaxX, innerMaxY, 0.5f * Pixel);

        DrawReticleSegment(handle, innerMinX, innerMinY, innerMinX + tickLen, innerMinY + tickThick, 0.5f * Pixel);
        DrawReticleSegment(handle, innerMinX, innerMinY, innerMinX + tickThick, innerMinY + tickLen, 0.5f * Pixel);

        DrawReticleSegment(handle, innerMaxX - tickLen, innerMinY, innerMaxX, innerMinY + tickThick, 0.5f * Pixel);
        DrawReticleSegment(handle, innerMaxX - tickThick, innerMinY, innerMaxX, innerMinY + tickLen, 0.5f * Pixel);
    }

    private static void DrawReticleSegment(DrawingHandleWorld handle, float x1, float y1, float x2, float y2, float border)
    {
        handle.DrawRect(new Box2(x1 - border, y1 - border, x2 + border, y2 + border), GreenOuter);
        handle.DrawRect(new Box2(x1, y1, x2, y2), GreenMid);
        var coreInset = 0.5f * Pixel;
        if (x2 - x1 > coreInset * 2 && y2 - y1 > coreInset * 2)
            handle.DrawRect(new Box2(x1 + coreInset, y1 + coreInset, x2 - coreInset, y2 - coreInset), GreenCore);
    }

    private static void DrawPurpleDot(DrawingHandleWorld handle, float cx, float cy, float outerHalfW, float outerHalfH)
    {
        var coreHalf = 1f * Pixel;
        handle.DrawRect(new Box2(cx - outerHalfW, cy - outerHalfH, cx + outerHalfW, cy + outerHalfH), PurpleOuter);
        handle.DrawRect(new Box2(cx - coreHalf - 0.5f * Pixel, cy - coreHalf - 0.5f * Pixel, cx + coreHalf + 0.5f * Pixel, cy + coreHalf + 0.5f * Pixel), PurpleMid);
        handle.DrawRect(new Box2(cx - coreHalf, cy - coreHalf, cx + coreHalf, cy + coreHalf), PurpleCore);
    }
}
