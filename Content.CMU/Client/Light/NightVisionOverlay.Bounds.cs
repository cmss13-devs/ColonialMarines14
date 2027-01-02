using System.Numerics;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;

namespace Content.Client._RMC14.NightVision;

public sealed partial class NightVisionOverlay
{
    internal static bool CanReachViewport(SpriteSystem sprites, Entity<SpriteComponent> sprite,
        Box2 view, Vector2 position)
    {
        if (view.Contains(position))
            return true;

        // Thermal vision can explicitly draw a sprite hidden by its container.
        // CalculateBounds returns a point for those. GetLocalBounds still includes
        // layer offsets, texture extents and scale. Use the farthest corner plus
        // the sprite offset to cover every camera and world rotation.
        var bounds = sprites.GetLocalBounds(sprite);
        var extent = Vector2.Max(Vector2.Abs(bounds.BottomLeft), Vector2.Abs(bounds.TopRight));
        var radius = extent.Length() + sprite.Comp.Offset.Length() + 1f / EyeManager.PixelsPerMeter;
        return !(position.X + radius < view.Left || position.X - radius > view.Right ||
                 position.Y + radius < view.Bottom || position.Y - radius > view.Top);
    }
}
