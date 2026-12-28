using Content.Shared.CMU14.Climbing;
using Content.Shared.Rotation;
using Content.Shared.Stunnable;
using Robust.Client.GameObjects;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Climbing;

public sealed partial class CMULedgeRollSystem : EntitySystem
{
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private IGameTiming _timing = default!;

    private static readonly TimeSpan RollTime = TimeSpan.FromSeconds(0.42);
    private readonly Dictionary<EntityUid, TimeSpan> _rolls = new();

    public override void Initialize()
    {
        // The normal knockdown animation also writes sprite rotation during the first few frames.
        UpdatesAfter.Add(typeof(AnimationPlayerSystem));
        SubscribeAllEvent<CMULedgeRollEvent>(OnRoll);
    }

    private void OnRoll(CMULedgeRollEvent ev)
    {
        if (TryGetEntity(ev.User, out var uid))
            _rolls[uid.Value] = _timing.CurTime;
    }

    public override void FrameUpdate(float frameTime)
    {
        foreach (var (uid, start) in _rolls)
        {
            var elapsed = _timing.CurTime - start;
            if (elapsed >= RollTime || TerminatingOrDeleted(uid))
                _rolls.Remove(uid);

            if (!HasComp<KnockedDownComponent>(uid) || !TryComp<SpriteComponent>(uid, out var sprite)
                || !TryComp<RotationVisualsComponent>(uid, out var pose))
                continue;

            // Take the long way into the prone pose without changing aim or collision.
            var delta = Angle.ShortestDistance(pose.VerticalRotation, pose.HorizontalRotation);
            var turn = delta.Theta - Math.CopySign(Math.Tau, delta.Theta);
            var rotation = elapsed >= RollTime
                ? pose.HorizontalRotation
                : pose.VerticalRotation + turn * Math.Clamp(elapsed / RollTime, 0, 1);
            _sprite.SetRotation((uid, sprite), rotation);
        }
    }
}
