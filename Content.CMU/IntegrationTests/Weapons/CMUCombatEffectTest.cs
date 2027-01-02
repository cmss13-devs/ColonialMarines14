using Content.Client.CMU14.Animations;
using Content.Client.CMU14.Particles;
using Content.Client.CMU14.Weapons.Ranged;
using Content.IntegrationTests.Fixtures;
using Content.Shared.CMU14.Particles;
using Robust.Client.Animations;
using Robust.Client.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Weapons;

public sealed class CMUCombatEffectTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly ProtoId<ParticleEffectPrototype> Spray = "CMUParticleBloodSplatterSpray";

    [Test]
    public async Task HitAndLungeMatchPropertyTracksAcrossFrameBoundaries()
    {
        await Client.WaitAssertion(() =>
        {
            var sprites = Client.System<SpriteSystem>();
            var map = Client.System<SharedMapSystem>().CreateMap(runMapInit: true);
            var reference = CEntMan.SpawnAtPosition(null, new EntityCoordinates(map, Vector2.Zero));
            var actual = CEntMan.SpawnAtPosition(null, new EntityCoordinates(map, Vector2.One));
            var first = CEntMan.EnsureComponent<SpriteComponent>(reference);
            var second = CEntMan.EnsureComponent<SpriteComponent>(actual);
            var peak = Vector2.Normalize(new Vector2(-5, 3)) * 0.15f;
            var tint = Color.Purple.WithAlpha(0.47f);
            var hit = Color.Gold;
            var oldHit = new AnimationTrackComponentProperty
            {
                ComponentType = typeof(SpriteComponent),
                Property = nameof(SpriteComponent.Color),
                KeyFrames = { new(hit, 0f), new(tint, 0.3f) },
            };
            var oldLunge = new AnimationTrackComponentProperty
            {
                ComponentType = typeof(SpriteComponent),
                Property = nameof(SpriteComponent.Offset),
                KeyFrames = { new(Vector2.Zero, 0f), new(peak, 0.1f * 0.4f), new(Vector2.Zero, 0.1f * 0.6f) },
            };
            Compare(oldHit, new CMUHitTrack(sprites, hit, tint, 0.3f));
            Compare(oldLunge, new CMULungeTrack(sprites, peak, 0.1f));

            void Compare(AnimationTrack original, AnimationTrack optimized)
            {
                foreach (var steps in new[] { new[] { 0f, 0.01f, 0.03f, 0.017f, 0.043f, 0.15f, 0.05f, 0.01f },
                             new[] { 0.1f * 0.4f, 0.1f * 0.6f, 0.2f }, new[] { 0.34f } })
                {
                    var a = original.InitPlayback();
                    var b = optimized.InitPlayback();
                    foreach (var dt in steps)
                    {
                        a = original.AdvancePlayback(reference, a.KeyFrameIndex, a.FramePlayingTime, dt);
                        b = optimized.AdvancePlayback(actual, b.KeyFrameIndex, b.FramePlayingTime, dt);
                        Assert.That(second.Color, Is.EqualTo(first.Color));
                        Assert.That(second.Offset, Is.EqualTo(first.Offset));
                    }
                }
            }
        });
    }

    [Test]
    public async Task ImpactBurstsReuseStorageWithoutCarryingStateIntoTheNextHit()
    {
        await Client.WaitAssertion(() =>
        {
            var particles = Client.System<ParticleSystem>();
            var map = Client.System<SharedMapSystem>().CreateMap(runMapInit: true);
            var coords = Client.System<SharedTransformSystem>().GetMapCoordinates(map);
            var angle = Angle.FromDegrees(67);
            var back = particles.WorldToEmitAngle(angle);
            particles.KillAll();
            var reference = particles.CreateParticle(Spray, coords, angle, Color.Yellow,
                new ParticleRuntimeOverrides { Intensity = 0.5f });
            Assert.That(reference, Is.Not.Null);
            var count = reference!.LiveCount;
            Assert.That(count, Is.Positive);
            var previous = reference.Particles.ToArray();
            particles.FrameUpdate(0.5f);
            Assert.That(particles.LiveParticleCount, Is.Zero);
            particles.SpawnImpact(Spray, coords, back, Color.Red, 0.5f);
            var current = particles.GetEmitters().Single();
            Assert.That(current.Handle, Is.Not.EqualTo(reference.Handle));
            Assert.That(current.EffectiveEmitAngle, Is.EqualTo(reference.EffectiveEmitAngle));
            Assert.That(current.ColorOverride, Is.EqualTo(Color.Red));
            Assert.That(current.LiveCount, Is.EqualTo(count));
            Assert.That(current.Particles, Is.EquivalentTo(previous));
            foreach (var p in current.Particles)
            {
                Assert.That(p.Age, Is.EqualTo(TimeSpan.Zero));
                Assert.That(p.Alive, Is.True);
                Assert.That(p.SpawnIntensity, Is.EqualTo(0.5f));
            }
            particles.StopEffect(reference.Handle);
            Assert.That(current.Exhausted, Is.False);
            particles.FrameUpdate(0.5f);
            Assert.That(particles.LiveParticleCount, Is.Zero);
        });
    }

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
