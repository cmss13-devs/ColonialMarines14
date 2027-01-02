using System.Numerics;
using Robust.Client.Animations;
using Robust.Client.GameObjects;

namespace Content.Client.CMU14.Animations;

// Keep the stock player, animation keys, interrupts and completion events. These
// two hot tracks know their target types and never box the interpolated value.
internal sealed class CMUHitTrack(SpriteSystem sprites, Color from, Color to, float duration) : AnimationTrack
{
    public override (int KeyFrameIndex, float FramePlayingTime) InitPlayback() => (-1, 0f);

    public override (int KeyFrameIndex, float FramePlayingTime) AdvancePlayback(object context, int prevKeyFrameIndex,
        float prevPlayingTime, float frameTime)
    {
        var time = prevPlayingTime + frameTime;
        var color = time <= 0f ? from : time > duration ? to : Color.InterpolateBetween(from, to, time / duration);
        sprites.SetColor((EntityUid) context, color);
        return (time <= 0f ? -1 : 0, time);
    }
}

internal sealed class CMULungeTrack(SpriteSystem sprites, Vector2 peak, float duration) : AnimationTrack
{
    public override (int KeyFrameIndex, float FramePlayingTime) InitPlayback() => (-1, 0f);

    public override (int KeyFrameIndex, float FramePlayingTime) AdvancePlayback(object context, int prevKeyFrameIndex,
        float prevPlayingTime, float frameTime)
    {
        var time = prevPlayingTime + frameTime;
        var outward = duration * 0.4f;
        var inward = duration * 0.6f;
        // AnimationTrackProperty uses segment durations and advances on a strict
        // greater-than comparison, even when a long frame crosses both segments.
        var segment = prevKeyFrameIndex;
        if (segment < 0 && time > 0f)
            segment = 0;
        if (segment == 0 && time > outward)
        {
            segment = 1;
            time -= outward;
        }
        var offset = segment switch
        {
            0 => Vector2.Lerp(Vector2.Zero, peak, time / outward),
            1 when time <= inward => Vector2.Lerp(peak, Vector2.Zero, time / inward),
            _ => Vector2.Zero,
        };
        sprites.SetOffset((EntityUid) context, offset);
        return (segment, time);
    }
}
