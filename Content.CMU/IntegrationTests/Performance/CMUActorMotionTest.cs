using System.Numerics;
using Content.Client.CMU14.ZLevels.Core;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.ZLevels.Core;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Robust.Client.GameObjects;
using Robust.Client.Timing;
using Robust.Server.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.IntegrationTests.CMU14.Performance;

public sealed class CMUActorMotionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task InterpolationKeepsEndpointsAndRechecksChangingGround()
    {
        NetEntity remote = default;
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var upper = maps.CreateMap(runMapInit: true);
            var lower = maps.CreateMap(runMapInit: true);
            var floor = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["CMFloorSteel"].TileId);
            foreach (var map in new[] { upper, lower })
            {
                var grid = SEntMan.EnsureComponent<MapGridComponent>(map);
                for (var i = 0; i <= 3; i++)
                    maps.SetTile(map, grid, new Vector2i(i, 0), floor);
            }
            var levels = Server.System<CMUZLevelsSystem>();
            Assert.That(levels.TryAddMapsIntoZNetwork(levels.CreateZNetwork(),
                new Dictionary<EntityUid, int> { [upper] = 0, [lower] = -1 }), Is.True);
            var actor = SSpawnAtPosition("CMXenoRunner", new EntityCoordinates(upper, 0.5f, 0.5f));
            Server.System<PvsOverrideSystem>().AddSessionOverride(actor, ServerSession!);
            remote = SEntMan.GetNetEntity(actor);
        });
        await Pair.RunTicksSync(12);
        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var actor = CEntMan.GetEntity(remote);
            var xform = CComp<TransformComponent>(actor);
            var height = CComp<CMUZPhysicsComponent>(actor);
            var moves = Client.System<TransformSystem>();
            var levels = Client.System<CMUClientZLevelsSystem>();
            var timing = Client.ResolveDependency<IClientGameTiming>();
            var map = xform.ParentUid;
            Entity<MapGridComponent> grid = (map, CComp<MapGridComponent>(map));
            var maps = Client.System<SharedMapSystem>();
            var original = timing.TickRemainder;
            var start = new Vector2(0.45f, 0.5f);
            var end = new Vector2(0.55f, 0.5f);
            var a = Angle.FromDegrees(350);
            var b = Angle.FromDegrees(10);
            const float dt = 1f / 60f;

            void Prepare(Vector2 destination, Angle facing, bool predicted = false)
            {
                moves.Reset();
                using (timing.StartStateApplicationArea())
                {
                    moves.SetCoordinates(actor, xform, new EntityCoordinates(map, start), a);
                    if (!predicted)
                        moves.SetLocalPositionRotation(actor, destination, facing, xform);
                }
                if (predicted)
                    moves.SetLocalPositionRotation(actor, destination, facing, xform);
                using (timing.StartStateApplicationArea())
                    moves.SetCoordinates(actor, xform, new EntityCoordinates(map, start), a);
            }

            void CheckFallback()
            {
                levels.FrameUpdate(dt);
                Assert.That(levels.CombinedActorMoves, Is.Zero);
                Assert.That(xform.LocalPosition, Is.EqualTo(start));
                moves.FrameUpdate(dt);
            }

            try
            {
                Prepare(end, b);
                foreach (var fraction in new[] { 0.2, 0.5, 0.9, 1.0 })
                {
                    timing.TickRemainder = timing.TickPeriod * fraction;
                    var step = (float) (timing.TickRemainder.TotalSeconds / timing.TickPeriod.TotalSeconds);
                    // Exercise the registered system order as well as the isolated passes.
                    CEntMan.EntitySysManager.FrameUpdate(dt);
                    Assert.That(levels.CombinedActorMoves, Is.EqualTo(1));
                    Assert.That(xform.LocalPosition, Is.EqualTo(Vector2.Lerp(start, end, step)));
                    Assert.That(xform.LocalRotation, Is.EqualTo(Angle.Lerp(a.Reduced(), b, step).Reduced()));
                    Assert.That(xform.ActivelyLerping, Is.True);
                    Assert.That(xform.NextPosition, Is.EqualTo(end));
                    Assert.That(xform.NextRotation, Is.EqualTo(b));
                }

                timing.TickRemainder = timing.TickPeriod * 0.5;
                Prepare(start, b);
                CheckFallback();
                Assert.That(xform.LocalRotation, Is.Not.EqualTo(a.Reduced()));
                Prepare(end, a.Reduced());
                CheckFallback();
                Assert.That(xform.LocalPosition.X, Is.GreaterThan(start.X));
                Prepare(start + new Vector2(2.1f, 0), b);
                CheckFallback();
                Assert.That(xform.LocalPosition, Is.EqualTo(start));
                Prepare(end, b, predicted: true);
                CheckFallback();

                Prepare(end, b);
                maps.SetTile(grid, Vector2i.Zero, Tile.Empty);
                CheckFallback();
                var steel = new Tile(Client.ResolveDependency<ITileDefinitionManager>()["CMFloorSteel"].TileId);
                maps.SetTile(grid, Vector2i.Zero, steel);
                Prepare(end, b);
                var deck = maps.CreateGridEntity(xform.MapID);
                maps.SetTile(deck, Vector2i.Zero, steel);
                CheckFallback();
                Assert.That(xform.ParentUid, Is.EqualTo(deck.Owner), "Stock traversal must transfer the actor to the deck.");
                moves.Reset();
                using (timing.StartStateApplicationArea())
                    moves.SetCoordinates(actor, xform, new EntityCoordinates(map, start));
                CEntMan.DeleteEntity(deck.Owner);

                Prepare(end, b);
                var support = CEntMan.SpawnAtPosition(null, new EntityCoordinates(map, 0.5f, 0.5f));
                var ramp = CEntMan.AddComponent<CMUZLevelHighGroundComponent>(support);
                ramp.HeightCurve = [0.35f, 0.35f];
                ramp.Stick = true;
                Assert.That(moves.AnchorEntity((support, CComp<TransformComponent>(support)), grid, Vector2i.Zero));
                CheckFallback();
                Assert.That(height.LocalPosition, Is.EqualTo(0.35f).Within(0.0001f));
            }
            finally
            {
                timing.TickRemainder = original;
                moves.Reset();
            }
        });
    }
}
