using System.Diagnostics;
using System.Numerics;
using System.Text;
using Content.Client._RMC14.Xenonids;
using ClientWounds = Content.Client._RMC14.Xenonids.Damage.RMCXenoDamageVisualsSystem;
using Content.Client.CMU14.Diagnostics.Performance;
using Content.Client.Movement.Systems;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Damage;
using Content.Shared._RMC14.Xenonids.Rest;
using Content.Shared._RMC14.Xenonids.Weeds;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Movement.Systems;
using Robust.Client.GameObjects;
using Robust.Server.GameStates;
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
    public async Task CrowdReusesStablePosesAndOnlyTracksActiveWounds()
    {
        var map = await Pair.CreateTestMap();
        var crowd = new NetEntity[120];
        await Server.WaitAssertion(() =>
        {
            var pvs = Server.System<PvsOverrideSystem>();
            for (var i = 0; i < crowd.Length; i++)
            {
                var pos = map.GridCoords.Offset(new Vector2(i % 12, i / 12));
                var uid = SSpawnAtPosition(i == 0 ? "CMXenoLarva" : "CMXenoRunner", pos);
                pvs.AddSessionOverride(uid, ServerSession!);
                crowd[i] = SEntMan.GetNetEntity(uid);
            }
        });
        await Pair.RunTicksSync(10);
        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var visuals = Client.System<XenoVisualizerSystem>();
            var wounds = Client.System<ClientWounds>();
            var appearance = Client.System<AppearanceSystem>();
            var larva = CEntMan.GetEntity(crowd[0]);
            var runner = CEntMan.GetEntity(crowd[1]);
            var mover = CEntMan.EnsureComponent<InputMoverComponent>(larva);
            var body = CComp<SpriteComponent>(larva);
            var sprite = CComp<SpriteComponent>(runner);
            var pose = body[XenoVisualLayers.Base];
            var injury = sprite[RMCDamageVisualLayers.Base];

            // Reference the previous frame pass on the same network entities. No
            // elapsed-time assertion. Only the amount of repeated work is invariant.
            int All()
            {
                var count = 0;
                var query = CEntMan.EntityQueryEnumerator<XenoComponent, SpriteComponent, AppearanceComponent>();
                while (query.MoveNext(out var uid, out _, out var drawn, out var data))
                {
                    visuals.UpdateSprite((uid, drawn, null, data, null, null));
                    count++;
                }
                return count;
            }

            int Changed()
            {
                visuals.Update(0);
                return visuals.RefreshPredictedPoses();
            }

            Assert.That(All(), Is.GreaterThanOrEqualTo(crowd.Length));
            Changed();
            Assert.That(Changed(), Is.Zero);
            double TimePass(Func<int> pass)
            {
                var start = Stopwatch.GetTimestamp();
                for (var i = 0; i < 80; i++)
                    pass();
                return Stopwatch.GetElapsedTime(start).TotalMicroseconds / 80;
            }

            var original = new double[7];
            var cached = new double[7];
            for (var i = 0; i < original.Length; i++)
            {
                original[i] = TimePass(All);
                cached[i] = TimePass(Changed);
            }
            TestContext.Out.WriteLine($"120 stable xenos, pose pass median CPU us {original.Order().ElementAt(3):F1} -> " +
                $"{cached.Order().ElementAt(3):F1}");

            mover.HeldMoveButtons = MoveButtons.Up;
            Assert.That(Changed(), Is.EqualTo(1));
            Assert.That(pose.RsiState.Name, Is.EqualTo("running"));
            mover.HeldMoveButtons = MoveButtons.Down;
            Assert.That(Changed(), Is.Zero, "direction changes use the same running state");
            mover.HeldMoveButtons = MoveButtons.None;
            Assert.That(Changed(), Is.EqualTo(1));
            Assert.That(pose.RsiState.Name, Is.EqualTo("alive"));

            var baseline = wounds.ActiveWounds;
            appearance.SetData(runner, RMCDamageVisuals.State, 1);
            appearance.FrameUpdate(0);
            wounds.FrameUpdate(0);
            Assert.That(wounds.ActiveWounds, Is.EqualTo(baseline + 1));
            Assert.That(injury.Visible, Is.True);
            appearance.SetData(runner, XenoVisualLayers.Base, XenoRestState.Resting);
            appearance.SetData(runner, RMCXenoStateVisuals.Resting, true);
            appearance.FrameUpdate(0);
            Changed();
            wounds.FrameUpdate(0);
            Assert.That(sprite[XenoVisualLayers.Base].RsiState.Name, Is.EqualTo("sleeping"));
            Assert.That(injury.RsiState.Name, Does.Contain("_rest_"));
            appearance.SetData(runner, RMCDamageVisuals.State, 0);
            appearance.FrameUpdate(0);
            wounds.FrameUpdate(0);
            Assert.That(wounds.ActiveWounds, Is.EqualTo(baseline));
            Assert.That(injury.Visible, Is.False);
        });
    }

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
