using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Utility;

namespace Content.Client.CMU14.TacticalMap;

internal static class CMUTacticalMapSprites
{
    internal static Texture GetBlipFrame(this SpriteSystem sprites, SpriteSpecifier.Rsi sprite, TimeSpan time)
    {
        // GetState accepts texture-relative prototype paths and provides a fallback for missing states.
        // Sample the resolved state directly. SpriteSystem.GetFrame reopens the original path as absolute.
        var state = sprites.GetState(sprite);
        if (!state.IsAnimated || state.TotalDelay <= 0)
            return state.Frame0;

        var elapsed = time.TotalSeconds % state.TotalDelay;
        for (var i = 0; i < state.DelayCount; i++)
        {
            elapsed -= state.GetDelay(i);
            if (elapsed <= 0)
                return state.GetFrame(RsiDirection.South, i);
        }

        return state.Frame0;
    }
}
