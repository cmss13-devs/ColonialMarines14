using System.Numerics;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Dynamics;

namespace Content.Client.CMU14.Audio;

public sealed partial class CMUAudioOcclusionSystem
{
    private EntityQuery<BroadphaseComponent> _broadphases;

    // 297.0.6 QueryRay walks to infinity before IntersectRayPenetration tests
    // distance. QueryAabb visits the same tree in the same child order. Bound
    // only the candidate search, then apply the original entry and exit tests.
    private float Trace(in Path path)
    {
        var direction = path.Delta / path.Distance;
        // A custom long ray can cover a large diagonal rectangle. Keep
        // stock traversal for those settings instead of scanning its area.
        if (path.Length is < 0 or > SharedAudioSystem.DefaultSoundRange || !float.IsFinite(path.Length))
        {
            var ray = new CollisionRay(path.From, direction, path.Mask);
            return _physics.IntersectRayPenetration(path.Map, ray, path.Length, path.Ignored);
        }

        if (!_maps.TryGetMap(path.Map, out var map))
            return 0;

        var end = path.From + direction.Normalized() * path.Length;
        var bounds = new Box2(Vector2.Min(path.From, end), Vector2.Max(path.From, end));
        var trace = new TraceState(this, new Ray(path.From, direction), path.Length, path.Mask, path.Ignored);
        trace.Visit(map.Value);
        _maps.FindGridsIntersecting(map.Value, bounds, ref trace,
            static (EntityUid uid, MapGridComponent _, ref TraceState state) =>
            {
                state.Visit(uid);
                return true;
            }, approx: true, includeMap: false);
        return trace.Penetration;
    }

    private struct TraceState(CMUAudioOcclusionSystem system, Ray world, float length, int mask, EntityUid ignored)
    {
        public float Penetration;
        private Ray _local;

        public void Visit(EntityUid uid)
        {
            if (!system._broadphases.TryComp(uid, out var broadphase))
                return;

            var (_, rotation, inverse) = system._transforms.GetWorldPositionRotationInvMatrix(uid);
            var from = Vector2.Transform(world.Position, inverse);
            var direction = new Angle(-rotation.Theta).RotateVec(world.Direction);
            _local = new Ray(from, direction);

            // Use the local direction used by the hit test. Allow for rounding
            // at either endpoint without moving the actual distance cutoff.
            var end = from + direction * length;
            var bounds = new Box2(Vector2.Min(from, end), Vector2.Max(from, end)).Enlarged(0.001f);
            broadphase.StaticTree.QueryAabb(ref this, Check, bounds, approx: true);
            broadphase.DynamicTree.QueryAabb(ref this, Check, bounds, approx: true);
        }

        private static bool Check(ref TraceState state, in FixtureProxy proxy)
        {
            state.Accumulate(proxy);
            return true;
        }

        private void Accumulate(FixtureProxy proxy)
        {
            if (proxy.Entity == ignored || !proxy.Fixture.Hard || (proxy.Fixture.CollisionLayer & mask) == 0 ||
                !_local.Intersects(proxy.AABB, out var distance, out var point) || distance > length)
                return;

            // Stock counts the complete thickness of a fixture entered by
            // the endpoint, even when its far side lies beyond the source.
            var reverse = new Ray(point + _local.Direction * proxy.AABB.Size.Length() * 2, -_local.Direction);
            if (reverse.Intersects(proxy.AABB, out _, out var exit))
                Penetration += (point - exit).Length();
        }
    }
}
