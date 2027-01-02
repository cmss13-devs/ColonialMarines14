#pragma warning disable RA0002 // Isolated client sprite tree.
using Content.Client.CMU14.Diagnostics.Performance;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Client.ComponentTrees;
using Robust.Client.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.CMU14.Diagnostics;

public sealed class CMUViewportCandidateTest : GameTest
{
    [Test]
    public async Task CaptureSeparatesLocalBrassFromLoadedAndHiddenItems()
    {
        await Client.WaitAssertion(() =>
        {
            var map = Client.System<SharedMapSystem>().CreateMap(out var id, runMapInit: true);
            try
            {
                var tree = Client.System<SpriteTreeSystem>();
                var sprites = Client.System<SpriteSystem>();
                var recorder = Client.System<CMUClientPerformanceSystem>();
                EntityUid Create(float x, bool spent)
                {
                    var uid = CEntMan.SpawnAtPosition("CMCartridgePistol9mm", new EntityCoordinates(map, new Vector2(x, 0)));
                    CComp<CartridgeAmmoComponent>(uid).Spent = spent;
                    return uid;
                }
                Create(1, false);
                Create(-1, true);
                Create(100, true);
                var hidden = Create(0, true);
                sprites.SetVisible((hidden, CComp<SpriteComponent>(hidden)), false);
                tree.UpdateTreePositions();
                var sample = recorder.CountScene(id, new Box2(-5, -5, 5, 5));
                Assert.That(sample.Live, Is.EqualTo(1));
                Assert.That(sample.Spent, Is.EqualTo(1));
                Assert.That(sample.Sprites, Is.EqualTo(2));
                Assert.That(sample.Drawable, Is.GreaterThanOrEqualTo(2));
                Assert.That(sample.Layers, Is.GreaterThanOrEqualTo(sample.Drawable));
                Assert.That(sample.CombinedWalls, Is.Zero);
                Assert.That(sample.Truncated, Is.False);
            }
            finally
            {
                CEntMan.DeleteEntity(map);
            }
        });
    }
}
