using System.Numerics;
using Content.Shared._RMC14.Xenonids;
using Content.Shared.Body;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Components;
using Robust.Client.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.ZLevels.Core;

public sealed partial class CMUClientZLevelsSystem
{
    [Dependency] private IGameTiming _motionTiming = default!;

    // TransformSystem uses a strict open interval for position interpolation.
    private const float MinDistance = 0.001f;
    private const float MaxDistance = 2f;

    internal int CombinedActorMoves { get; private set; }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        // Use the same fraction as TransformSystem.FrameUpdate in stock 297.0.6.
        var step = (float) (_motionTiming.TickRemainder.TotalSeconds / _motionTiming.TickPeriod.TotalSeconds);
        CombinedActorMoves = 0;
        if (step is < 0f or > 1f || _motionTiming.ApplyingState)
            return;

        var local = _player.LocalEntity;
        var physics = GetEntityQuery<PhysicsComponent>();
        var human = GetEntityQuery<VisualBodyComponent>();
        var xeno = GetEntityQuery<XenoComponent>();
        var pulled = GetEntityQuery<PullableComponent>();
        var puller = GetEntityQuery<PullerComponent>();
        var actors = EntityQueryEnumerator<MobStateComponent, TransformComponent, CMUZPhysicsComponent>();
        while (actors.MoveNext(out var uid, out _, out var transform, out var height))
        {
            if (!transform.ActivelyLerping || transform.PredictedLerp ||
                transform.NextPosition is not { } destination || transform.NextRotation is not { } facing ||
                uid == local || transform.ParentUid != transform.LerpParent ||
                transform.Anchored || transform.NoLocalRotation || transform.GridUid != transform.ParentUid ||
                transform.MapUid is not { } map || !transform.ParentUid.IsValid())
                continue;

            // Match the engine's movement limits, shortest-angle interpolation and
            // approximate comparisons. Leave one-axis changes and teleports alone.
            var distance = (destination - transform.PrevPosition).LengthSquared();
            if (distance is not (> MinDistance * MinDistance and < MaxDistance * MaxDistance))
                continue;
            var position = Vector2.Lerp(transform.PrevPosition, destination, step);
            if (transform.LocalPosition.EqualsApprox(position))
                continue;
            var angle = Angle.Lerp(transform.PrevRotation, facing, step).Reduced();
            if (transform.LocalRotation.EqualsApprox(angle))
                continue;

            if (!physics.TryComp(uid, out var body) || body.Predict ||
                !human.HasComp(uid) && !xeno.HasComp(uid) ||
                pulled.TryComp(uid, out var drag) && drag.BeingPulled ||
                puller.TryComp(uid, out var hold) && hold.Pulling != null)
                continue;

            var parent = transform.ParentUid;
            if (parent == map)
            {
                if (!IsFlatClientStep(uid, height, map, transform.LocalPosition, position))
                    continue;
            }
            else
            {
                // Ordinary child grids have no ground snap. Keep the normal path on
                // linked dropship decks and anywhere CheckTraversal could reparent us.
                if (IsZPhysicsParent(transform))
                    continue;
                var world = Vector2.Transform(position, Transform(parent).LocalMatrix);
                if (!_map.TryFindGridAt(map, world, out var grid, out _) || grid != parent)
                    continue;
            }

            // SetCoordinates updates both fields in one MoveEvent without starting
            // another lerp. The stock pass still owns its queue and endpoints. Its two
            // setters see the same values, avoiding a second recursive tree walk.
            _transform.SetCoordinates(uid, transform, new EntityCoordinates(parent, position), angle);
            CombinedActorMoves++;
        }
    }

    private void OnClientGroundMove(Entity<CMUZPhysicsComponent> ent, ref MoveEvent args)
    {
        if (_motionTiming.ApplyingState || args.Component.Anchored || !IsZPhysicsParent(args.Component))
            return;

        if (!args.ParentChanged && args.Component.MapUid == args.NewPosition.EntityId &&
            IsFlatClientStep(ent.Owner, ent.Comp, args.NewPosition.EntityId,
                args.OldPosition.Position, args.NewPosition.Position))
            return;

        OnZPhysicsMoveGroundSnap(ent, ref args);
    }
}
