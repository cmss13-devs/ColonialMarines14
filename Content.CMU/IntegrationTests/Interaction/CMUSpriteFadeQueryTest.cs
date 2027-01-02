using System.Linq;
using Content.Client.Clickable;
using Content.Client.Gameplay;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Sprite;
using Content.Shared.Sprite;
using Robust.Client.ComponentTrees;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.State;

namespace Content.IntegrationTests.CMU14.Interaction;

public sealed class CMUSpriteFadeQueryTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task OverlappingSpritesKeepTheOriginalBottomHitWithoutAllocatingHitLists()
    {
        await Pair.RunUntilSynced();
        var states = Client.ResolveDependency<IStateManager>();
        await Client.WaitPost(() => states.RequestStateChange<GameplayState>());
        await Pair.RunTicksSync(1);
        await Client.WaitAssertion(() =>
        {
            var gameplay = (GameplayState) states.CurrentState;
            var map = Client.System<SharedMapSystem>().CreateMap(out var id, runMapInit: true);
            var point = new MapCoordinates(Vector2.Zero, id);
            var eye = Client.ResolveDependency<IEyeManager>().CurrentEye;
            var tree = Client.System<SpriteTreeSystem>();
            var sprites = Client.System<SpriteSystem>();
            var ordinary = CEntMan.GetEntityQuery<SpriteFadeComponent>();
            var marine = CEntMan.GetEntityQuery<RMCSpriteFadeComponent>();
            var targets = new List<EntityUid>();
            for (var i = 0; i < 40; i++)
            {
                var uid = CEntMan.SpawnAtPosition("Table", new EntityCoordinates(map, Vector2.Zero));
                CEntMan.EnsureComponent<ClickableComponent>(uid).Bounds =
                    new ClickableComponent.DirBoundData { All = Box2.CenteredAround(Vector2.Zero, Vector2.One) };
                sprites.SetDrawDepth((uid, CComp<SpriteComponent>(uid)), i / 2);
                if (i >= 2 && i % 3 == 0)
                    CEntMan.EnsureComponent<SpriteFadeComponent>(uid);
                else
                    CEntMan.RemoveComponent<SpriteFadeComponent>(uid);
                if (i % 5 == 0)
                    CEntMan.EnsureComponent<RMCSpriteFadeComponent>(uid);
                else
                    CEntMan.RemoveComponent<RMCSpriteFadeComponent>(uid);
            }
            tree.FrameUpdate(0);
            var hits = gameplay.GetClickableEntities(point, eye, false).ToList();
            Assert.That(hits.Count, Is.EqualTo(40));
            CEntMan.RemoveComponent<SpriteFadeComponent>(hits[^1]);
            Assert.That(ordinary.HasComp(hits[^1]), Is.False);
            var last = gameplay.CMUCollectFadeTargets(point, ordinary, targets, false, true);
            Assert.That(last, Is.EqualTo(hits[^1]));
            Assert.That(targets, Is.EquivalentTo(hits.Where(uid => ordinary.HasComp(uid))));
            CEntMan.AddComponent<SpriteFadeComponent>(hits[^1]);
            Assert.That(gameplay.CMUCollectFadeTargets(point, ordinary, targets, false, true), Is.EqualTo(hits[^1]));
            Assert.That(targets, Does.Contain(hits[^1]));

            var all = gameplay.GetClickableEntities(point, eye, false, true).ToList();
            gameplay.CMUCollectFadeTargets(point, marine, targets, true, false);
            Assert.That(targets, Is.EquivalentTo(all.Where(uid => marine.HasComp(uid))));
            const int samples = 100;
            var matchCount = 0;
            var start = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < samples; i++)
            {
                foreach (var uid in gameplay.GetClickableEntities(point, eye, false, true))
                {
                    if (marine.HasComp(uid))
                        matchCount++;
                }
            }
            var baseline = GC.GetAllocatedBytesForCurrentThread() - start;
            Assert.That(matchCount, Is.EqualTo(targets.Count * samples));
            start = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < samples; i++)
                gameplay.CMUCollectFadeTargets(point, marine, targets, true, false);
            var filtered = GC.GetAllocatedBytesForCurrentThread() - start;
            TestContext.Out.WriteLine($"Fade query bytes across {samples} queries, full list {baseline}, filtered {filtered}");
            Assert.That(filtered, Is.LessThan(baseline));
            gameplay.CMUCollectFadeTargets(new MapCoordinates(new Vector2(20f), id), marine, targets, true, false);
            Assert.That(targets, Is.Empty);
        });
    }
}
