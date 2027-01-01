using System.Numerics;
using Content.Shared._RMC14.Xenonids;
using Content.Shared.CMU14.Xenonids.Queen;
using Robust.Client.GameObjects;
using Robust.Client.Player;

namespace Content.Client.CMU14.Xenonids.Queen;

/// <summary>
/// Makes Closing Bloom resin lattices semi-transparent for nearby xenonids.
/// </summary>
public sealed partial class CMUQueenClosingBloomVisualSystem : EntitySystem
{
    private const float NearbyLocalXenoRangeSquared = 2.5f * 2.5f;
    private const float NearbyAnyXenoRangeSquared = 1.25f * 1.25f;
    private const float TransparentAlpha = 0.45f;
    private const float OpaqueAlpha = 1f;
    private const float FadeSpeed = 12f;

    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private readonly List<Vector2> _xenoPositions = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var local = _player.LocalEntity;
        var isLocalXeno = local is { } player && HasComp<XenoComponent>(player);
        var localMap = isLocalXeno ? Transform(local!.Value).MapID : default;
        var localPos = isLocalXeno ? _transform.GetWorldPosition(local!.Value) : Vector2.Zero;

        _xenoPositions.Clear();
        if (isLocalXeno)
        {
            var xenos = EntityQueryEnumerator<XenoComponent, TransformComponent>();
            while (xenos.MoveNext(out var xenoUid, out _, out var xenoXform))
            {
                if (xenoXform.MapID != localMap)
                    continue;

                _xenoPositions.Add(_transform.GetWorldPosition(xenoUid));
            }
        }

        var blend = Math.Clamp(frameTime * FadeSpeed, 0f, 1f);
        var lattices = EntityQueryEnumerator<CMUQueenResinLatticeComponent, SpriteComponent, TransformComponent>();
        while (lattices.MoveNext(out var uid, out _, out var sprite, out var xform))
        {
            var targetAlpha = OpaqueAlpha;
            if (isLocalXeno && xform.MapID == localMap)
            {
                var latticePos = _transform.GetWorldPosition(uid);
                if (Vector2.DistanceSquared(localPos, latticePos) <= NearbyLocalXenoRangeSquared)
                {
                    targetAlpha = TransparentAlpha;
                }
                else
                {
                    foreach (var xenoPos in _xenoPositions)
                    {
                        if (Vector2.DistanceSquared(xenoPos, latticePos) <= NearbyAnyXenoRangeSquared)
                        {
                            targetAlpha = TransparentAlpha;
                            break;
                        }
                    }
                }
            }

            if (MathF.Abs(sprite.Color.A - targetAlpha) <= 0.01f)
            {
                if (sprite.Color.A != targetAlpha)
                    _sprite.SetColor((uid, sprite), sprite.Color.WithAlpha(targetAlpha));
                continue;
            }

            var nextAlpha = MathHelper.Lerp(sprite.Color.A, targetAlpha, blend);
            _sprite.SetColor((uid, sprite), sprite.Color.WithAlpha(nextAlpha));
        }
    }
}
