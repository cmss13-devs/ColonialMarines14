using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared.CCVar;
using Content.Shared.CMU14.Weapons.Ranged;
using Content.Shared.Stacks;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;

namespace Content.IntegrationTests.CMU14.Weapons;

public sealed class CMUSpentCasingPredictionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task OrdinaryGunfirePreservesCasesAndSharesOneSoundLimitAcrossVariants()
    {
        var map = await Pair.CreateTestMap();
        var cases = new List<EntityUid>();
        await Server.WaitAssertion(() =>
        {
            var shooter = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, shooter);
            var gun = SSpawnAtPosition("CMWeaponPistolM1984", map.GridCoords);
            var guns = Server.System<SharedGunSystem>();
            Server.ResolveDependency<IConfigurationManager>().SetCVar(CCVars.CMUTransientAudioPerFile, 2);
            for (var i = 0; i < 6; i++)
            {
                var uid = SSpawnAtPosition("CMCartridgePistol9mm", map.GridCoords);
                var cartridge = SComp<CartridgeAmmoComponent>(uid);
                cartridge.EjectSound = new SoundPathSpecifier($"/Audio/Weapons/Guns/Casings/casing_fall_{1 + i % 3}.ogg");
                cases.Add(uid);
                var projectiles = guns.Shoot((gun, SComp<GunComponent>(gun)), uid,
                    map.GridCoords, map.GridCoords.Offset(Vector2.UnitX), out _, shooter);
                Assert.That(projectiles, Has.Count.EqualTo(1));
                Assert.That(cartridge.Spent, Is.True);
                Assert.That(SComp<ThrownItemComponent>(uid).PlayLandSound, Is.False);
                Assert.That(SEntMan.HasComponent<CMUSpentCasingComponent>(uid), Is.True);
            }

            var sounds = SEntMan.EntityQuery<AudioComponent>().Select(a => a.FileName);
            Assert.That(sounds.Count(file => file.Contains("/Casings/")), Is.EqualTo(2));
        });

        await Pair.RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            foreach (var uid in cases)
            {
                Assert.That(SEntMan.HasComponent<ThrownItemComponent>(uid), Is.False);
                Assert.That(SComp<PhysicsComponent>(uid).BodyType, Is.EqualTo(BodyType.Static));
                Assert.That(SComp<PhysicsComponent>(uid).CanCollide, Is.False);
                Assert.That(SEntMan.HasComponent<FixturesComponent>(uid), Is.True);
                Assert.That(SEntMan.IsQueuedForDeletion(uid), Is.False);
            }
        });
    }

    [Test]
    public async Task OnlyServerStripsStackFromEjectedShell()
    {
        var map = await Pair.CreateTestMap();
        NetEntity gunNet = default;
        NetEntity shellNet = default;
        await Server.WaitPost(() =>
        {
            var shooter = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, shooter);
            gunNet = SEntMan.GetNetEntity(SSpawnAtPosition("CMUWeaponRevolverLACNJudge", map.GridCoords));
            var shell = SSpawnAtPosition("CMShellShotgunBuckshot1", map.GridCoords);
            Server.System<SharedStackSystem>().SetCount((shell, SComp<StackComponent>(shell)), 1);
            shellNet = SEntMan.GetNetEntity(shell);
        });
        await Pair.RunUntilSynced();

        await Client.WaitAssertion(() =>
        {
            var gun = CEntMan.GetEntity(gunNet);
            var shell = CEntMan.GetEntity(shellNet);
            var stack = CEntMan.GetComponent<StackComponent>(shell);
            var ammo = CEntMan.GetComponent<CartridgeAmmoComponent>(shell);
            var from = CEntMan.GetComponent<TransformComponent>(gun).Coordinates;
            // Reach spent ejection even with projectile prediction disabled in the test client.
            ammo.Spent = true;
            Client.System<SharedGunSystem>().Shoot((gun, CEntMan.GetComponent<GunComponent>(gun)),
                [(shell, ammo)], from, from.Offset(Vector2.UnitX), out _);
            Assert.That(CEntMan.GetComponent<StackComponent>(shell), Is.SameAs(stack));
            Assert.That(Client.System<SharedStackSystem>().GetMaxCount(stack), Is.EqualTo(5));
            Assert.That(CEntMan.HasComponent<CMUSpentCasingComponent>(shell), Is.False);
        });

        await Server.WaitAssertion(() =>
        {
            var gun = SEntMan.GetEntity(gunNet);
            var shell = SEntMan.GetEntity(shellNet);
            var ammo = SComp<CartridgeAmmoComponent>(shell);
            Server.System<SharedGunSystem>().Shoot((gun, SComp<GunComponent>(gun)),
                [(shell, ammo)], map.GridCoords, map.GridCoords.Offset(Vector2.UnitX), out _);
            Assert.That(ammo.Spent, Is.True);
            Assert.That(SEntMan.HasComponent<CMUSpentCasingComponent>(shell), Is.True);
            Assert.That(SEntMan.HasComponent<StackComponent>(shell), Is.False);
        });
        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var shell = CEntMan.GetEntity(shellNet);
            Assert.That(CEntMan.GetComponent<CartridgeAmmoComponent>(shell).Spent, Is.True);
            Assert.That(CEntMan.HasComponent<StackComponent>(shell), Is.False);
        });
    }
}
