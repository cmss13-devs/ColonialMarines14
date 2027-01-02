using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.ZLevels.Core;
using Content.Shared.CMU14.ZLevels;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Robust.Server.GameObjects;

namespace Content.IntegrationTests.CMU14.ZLevels;

public sealed class CMUZMovingProbeTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task RemoteViewFollowsEveryTickBetweenRefreshesAndAfterResubscribing()
    {
        var camera = EntityUid.Invalid;
        var lower = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            Server.CfgMan.SetCVar(CMUZLevelsCVars.Enabled, true);
            var maps = Server.System<SharedMapSystem>();
            lower = maps.CreateMap(runMapInit: true);
            var upper = maps.CreateMap(runMapInit: true);
            var levels = Server.System<CMUZLevelsSystem>();
            var network = levels.CreateZNetwork();
            Assert.That(levels.TryAddMapsIntoZNetwork(network, new() { [lower] = 0, [upper] = 1 }), Is.True);
            camera = SEntMan.SpawnAtPosition(null, new EntityCoordinates(upper, Vector2.Zero));
            SEntMan.AddComponent<EyeComponent>(camera);
            SEntMan.AddComponent<CMUZLevelViewerComponent>(camera);
        });

        await Pair.RunTicksSync(20);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<CMUZLevelViewerComponent>(camera).Eyes, Is.Empty);
            Server.System<ViewSubscriberSystem>().AddViewSubscriber(camera, ServerSession!);
        });
        await Pair.RunTicksSync(20);

        // Cover both the 4 Hz discovery ticks and all the movement-only ticks in between.
        for (var i = 1; i <= 20; i++)
        {
            var next = new Vector2(0.25f * i, 0.5f);
            await Server.WaitPost(() => Server.System<SharedTransformSystem>().SetWorldPosition(camera, next));
            await Pair.RunTicksSync(1);
            await Server.WaitAssertion(() =>
            {
                var eyes = SComp<CMUZLevelViewerComponent>(camera).Eyes;
                Assert.That(eyes, Has.Count.EqualTo(1));
                Assert.That(SComp<TransformComponent>(eyes[0]).MapUid, Is.EqualTo(lower));
                Assert.That(Server.System<SharedTransformSystem>().GetWorldPosition(eyes[0]), Is.EqualTo(next));
            });
        }

        await Server.WaitPost(() => Server.System<ViewSubscriberSystem>().RemoveViewSubscriber(camera, ServerSession!));
        await Pair.RunTicksSync(20);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<CMUZLevelViewerComponent>(camera).Eyes, Is.Empty);
            Server.System<ViewSubscriberSystem>().AddViewSubscriber(camera, ServerSession!);
        });
        await Pair.RunTicksSync(20);
        await Server.WaitAssertion(() =>
        {
            var eyes = SComp<CMUZLevelViewerComponent>(camera).Eyes;
            Assert.That(eyes, Has.Count.EqualTo(1));
            Assert.That(ServerSession!.ViewSubscriptions, Does.Contain(eyes[0]));
        });
    }
}
