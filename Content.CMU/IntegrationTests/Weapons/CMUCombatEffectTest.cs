using Content.Client.CMU14.Weapons.Ranged;
using Content.IntegrationTests.Fixtures;
using Robust.Client.GameObjects;

namespace Content.IntegrationTests.CMU14.Weapons;

public sealed class CMUCombatEffectTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task FlashAndImpactRespectTheirOwnLifetimesAndEarlyDespawn()
    {
        await Client.WaitAssertion(() =>
        {
            var map = CEntMan.System<SharedMapSystem>().CreateMap(runMapInit: true);
            var coords = new EntityCoordinates(map, Vector2.Zero);
            var effects = Client.System<CMUCombatEffectSystem>();
            var flash = CEntMan.SpawnAtPosition("MuzzleFlashEffect", coords);
            var light = CEntMan.AddComponent<PointLightComponent>(flash);
            var lights = Client.System<SharedPointLightSystem>();
            lights.SetEnabled(flash, true, light);
            lights.SetEnergy(flash, 5f, light);
            effects.StartFlash(flash, 0.4f);
            var impact = CEntMan.SpawnAtPosition("BulletImpactEffect", coords);
            effects.StartFlick((impact, CComp<SpriteComponent>(impact)), 0.25f);
            var early = CEntMan.SpawnAtPosition("BulletImpactEffect", coords);
            effects.StartFlick((early, CComp<SpriteComponent>(early)), 0.25f);
            CEntMan.DeleteEntity(early);

            effects.FrameUpdate(0.2f);
            Assert.That(CComp<SpriteComponent>(flash).Color.A, Is.EqualTo(0.5f).Within(0.01f));
            Assert.That(light.Energy, Is.EqualTo(2.5f).Within(0.01f));
            Assert.That(light.Enabled, Is.True);
            Assert.That(CEntMan.IsQueuedForDeletion(impact), Is.False);
            effects.FrameUpdate(0.1f);
            Assert.That(CEntMan.IsQueuedForDeletion(impact), Is.True);
            Assert.That(CEntMan.IsQueuedForDeletion(flash), Is.False);
            effects.FrameUpdate(0.11f);
            Assert.That(light.Enabled, Is.False);
            Assert.That(light.Energy, Is.Zero);
            Assert.That(CEntMan.IsQueuedForDeletion(flash), Is.True);
        });
    }
}
