#pragma warning disable RA0002 // Local clone presentation and client-only map.
using Content.Client.Animations;
using Content.IntegrationTests.Fixtures;
using Robust.Client.GameObjects;

namespace Content.IntegrationTests.CMU14.Performance;

public sealed class CMUPickupMotionTest : GameTest
{
    [Test]
    public async Task PickupsMoveLinearlyAndRetireWithoutRegisteringPlayback()
    {
        await Client.WaitAssertion(() =>
        {
            var map = Client.System<SharedMapSystem>().CreateMap(runMapInit: true);
            try
            {
                var start = new EntityCoordinates(map, new Vector2(-2, 4));
                var end = new Vector2(4, 6);
                var original = CEntMan.SpawnAtPosition("Table", start);
                var system = Client.System<EntityPickupAnimationSystem>();
                var clones = new List<EntityUid>();
                for (var i = 0; i < 64; i++)
                    system.AnimateEntityPickup(original, start, end, Angle.FromDegrees(45));
                var query = CEntMan.EntityQueryEnumerator<EntityPickupAnimationComponent, TransformComponent>();
                while (query.MoveNext(out var uid, out _, out var transform))
                {
                    if (transform.MapUid != map)
                        continue;
                    Assert.That(CComp<AnimationPlayerComponent>(uid).PlayingAnimationCount, Is.Zero);
                    Assert.That(CComp<SpriteComponent>(uid).Visible, Is.True);
                    Assert.That(transform.LocalPosition, Is.EqualTo(start.Position));
                    clones.Add(uid);
                }
                Assert.That(clones, Has.Count.EqualTo(64));
                CEntMan.DeleteEntity(clones[0]);
                system.FrameUpdate(0.0625f);
                Assert.That(CComp<TransformComponent>(clones[1]).LocalPosition, Is.EqualTo(new Vector2(1, 5)));
                system.FrameUpdate(0.0625f);
                foreach (var clone in clones)
                    Assert.That(CEntMan.EntityExists(clone), Is.False);
                Assert.That(CEntMan.EntityExists(original), Is.True);
                system.FrameUpdate(0.125f);
            }
            finally
            {
                CEntMan.DeleteEntity(map);
            }
        });
    }
}
