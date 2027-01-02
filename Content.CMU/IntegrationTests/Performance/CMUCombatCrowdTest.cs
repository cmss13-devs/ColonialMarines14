using System.Numerics;
using System.Text;
using Content.Client.CMU14.Diagnostics.Performance;
using Content.Client.Movement.Systems;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Xenonids.Weeds;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Movement.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.CMU14.Performance;

[TestFixture]
public sealed class CMUCombatCrowdTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task PullingARemoteHumanRestoresWeedContactUntilRelease()
    {
        var map = await Pair.CreateTestMap();
        var session = ServerSession!;
        EntityUid player = default, target = default;
        NetEntity targetNet = default, weedNet = default;
        await Server.WaitPost(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["CMFloorSteel"].TileId);
            maps.SetTile(map.Grid, map.Grid.Comp, Vector2i.Zero, plating);
            var pos = maps.GridTileToLocal(map.Grid, map.Grid, Vector2i.Zero);
            weedNet = SEntMan.GetNetEntity(SSpawnAtPosition("XenoWeeds", pos));
            player = SSpawnAtPosition("CMMobHuman", pos.Offset(new Vector2(-0.35f, 0)));
            target = SSpawnAtPosition("CMMobHuman", pos.Offset(new Vector2(0.35f, 0)));
            targetNet = SEntMan.GetNetEntity(target);
            Server.PlayerMan.SetAttachedEntity(session, player);
        });
        await Check(false);
        await Server.WaitAssertion(() => Assert.That(Server.System<PullingSystem>().TryStartPull(player, target), Is.True));
        await Check(true);
        await Server.WaitAssertion(() => Assert.That(Server.System<PullingSystem>().TryStopPull(target,
            SComp<PullableComponent>(target), player), Is.True));
        await Check(false);

        async Task Check(bool active)
        {
            await Pair.RunUntilSynced();
            await Client.WaitAssertion(() =>
            {
                var uid = CEntMan.GetEntity(targetNet);
                Assert.That(CEntMan.GetComponent<PhysicsComponent>(uid).Predict, Is.EqualTo(active));
                var touching = Client.System<SharedPhysicsSystem>().GetContactingEntities(uid);
                Assert.That(touching.Contains(CEntMan.GetEntity(weedNet)), Is.EqualTo(active));
            });
        }
    }

    [Test]
    public async Task WeedSensorsFollowControlWithoutChangingObserverSpeedOrCamera()
    {
        const int count = 120;
        var map = await Pair.CreateTestMap();
        var actors = new NetEntity[count];
        var weeds = new NetEntity[count];
        var speeds = new float[count];
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["CMFloorSteel"].TileId);
            for (var i = 0; i < count; i++)
            {
                var tile = new Vector2i(i % 12 - 6, i / 12 - 5);
                maps.SetTile(map.Grid, map.Grid.Comp, tile, plating);
                var pos = maps.GridTileToLocal(map.Grid, map.Grid, tile);
                weeds[i] = SEntMan.GetNetEntity(SSpawnAtPosition("XenoWeeds", pos));
                actors[i] = SEntMan.GetNetEntity(SSpawnAtPosition(i % 2 == 0 ? "CMMobHuman" : "CMXenoRunner", pos));
            }

            Server.PlayerMan.SetAttachedEntity(ServerSession!, SEntMan.GetEntity(actors[66]));
        });
        await Pair.RunTicksSync(10);
        await Pair.RunUntilSynced();
        await Server.WaitAssertion(() =>
        {
            var physics = Server.System<SharedPhysicsSystem>();
            for (var i = 0; i < count; i++)
            {
                var actor = SEntMan.GetEntity(actors[i]);
                Assert.That(physics.GetContactingEntities(actor), Does.Contain(SEntMan.GetEntity(weeds[i])), $"Server sensor {i}");
                Assert.That(SComp<AffectableByWeedsComponent>(actor).OnXenoWeeds, Is.True);
                speeds[i] = SComp<MovementSpeedModifierComponent>(actor).WalkSpeedModifier;
            }
        });

        await Client.WaitAssertion(() =>
        {
            var physics = Client.System<SharedPhysicsSystem>();
            var movement = Client.System<MovementSpeedModifierSystem>();
            var eyes = Client.System<ContentEyeSystem>();
            var local = CEntMan.GetEntity(actors[66]);
            var localEye = CEntMan.GetComponent<EyeComponent>(local);
            var remote = CEntMan.GetEntity(actors[67]);
            var remoteEye = CEntMan.GetComponent<EyeComponent>(remote);
            var sensors = 0;
            for (var i = 0; i < count; i++)
            {
                var actor = CEntMan.GetEntity(actors[i]);
                var weed = CEntMan.GetEntity(weeds[i]);
                var contact = physics.GetContactingEntities(actor).Contains(weed);
                if (contact)
                    sensors++;
                Assert.That(contact, Is.EqualTo(i == 66), $"Client sensor {i}");
                movement.RefreshMovementSpeedModifiers(actor);
                Assert.That(CEntMan.GetComponent<AffectableByWeedsComponent>(actor).OnXenoWeeds, Is.True, $"Weed flag {i}");
                Assert.That(CEntMan.GetComponent<MovementSpeedModifierComponent>(actor).WalkSpeedModifier,
                    Is.EqualTo(speeds[i]).Within(0.0001f), $"Observed speed {i}");
            }
            TestContext.Out.WriteLine($"Overlapping weed contacts in {count} actors: {count} server, {sensors} client.");
            var report = new StringBuilder();
            Client.System<CMUClientPerformanceSystem>().AppendCombatContacts(report);
            TestContext.Out.WriteLine(report.ToString());
            Assert.That(report.ToString(), Does.Contain($"actors={count} "));
            Assert.That(report.ToString(), Does.Contain("truncated=False"));

            var eyeSystem = Client.System<SharedEyeSystem>();
            eyeSystem.SetOffset(local, Vector2.One, localEye);
            eyeSystem.SetOffset(remote, Vector2.One, remoteEye);
            Assert.That(eyes.CMUTryReplayLocalEye(local, remoteEye.Eye), Is.False, "Keep full updates on camera handoff");
            Assert.That(eyes.CMUTryReplayLocalEye(null, localEye.Eye), Is.False);
            Assert.That(eyes.CMUTryReplayLocalEye(local, localEye.Eye), Is.True);
            Assert.That(localEye.Offset, Is.EqualTo(Vector2.Zero));
            Assert.That(remoteEye.Offset, Is.EqualTo(Vector2.One));
            eyes.FrameUpdate(0f);
            Assert.That(remoteEye.Offset, Is.EqualTo(Vector2.Zero));
        });

        // Stay still while switching from a human to a xeno. No movement should
        // be required to discover the newly controlled actor's floor contact.
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession!, SEntMan.GetEntity(actors[67])));
        await Pair.RunTicksSync(5);
        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var physics = Client.System<SharedPhysicsSystem>();
            var previous = CEntMan.GetEntity(actors[66]);
            var current = CEntMan.GetEntity(actors[67]);
            Assert.That(CEntMan.GetComponent<PhysicsComponent>(current).Predict, Is.True);
            Assert.That(physics.GetContactingEntities(current), Does.Contain(CEntMan.GetEntity(weeds[67])));
            Assert.That(physics.GetContactingEntities(previous), Does.Not.Contain(CEntMan.GetEntity(weeds[66])));
        });
    }
}
