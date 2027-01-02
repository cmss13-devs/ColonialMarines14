using System.Numerics;

namespace Content.Client.Animations;

public sealed partial class EntityPickupAnimationComponent
{
    internal Vector2 Start;
    internal Vector2 End;
    internal float Elapsed;
}

public sealed partial class EntityPickupAnimationSystem
{
    private const float PickupDuration = 0.125f;
    private readonly List<EntityUid> _finishedPickups = new();

    // Stock 297 checks metadata before retiring playback. Deleting a clone from
    // AnimationCompletedEvent leaves that playback in its active list. Drive the
    // short linear motion only while the temporary component still exists.
    public override void FrameUpdate(float frameTime)
    {
        var pickups = EntityQueryEnumerator<EntityPickupAnimationComponent, TransformComponent>();
        while (pickups.MoveNext(out var uid, out var pickup, out var transform))
        {
            pickup.Elapsed += frameTime;
            if (pickup.Elapsed >= PickupDuration)
            {
                _finishedPickups.Add(uid);
                continue;
            }

            var position = Vector2.Lerp(pickup.Start, pickup.End, pickup.Elapsed / PickupDuration);
            _transform.SetLocalPositionNoLerp(uid, position, transform);
        }

        foreach (var uid in _finishedPickups)
            Del(uid);
        _finishedPickups.Clear();
    }
}
