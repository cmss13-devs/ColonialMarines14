using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared.CMU14.Round.GunGame;
using Content.Shared.CMU14.Weapons.Ranged;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Round;

public sealed class CMUGunGameCasingTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task ArenaShotsProduceProjectilesWithoutThrowingOrPlayingCases()
    {
        var map = await Pair.CreateTestMap();
        EntityUid shooter = default, pistol = default, round = default;
        NetEntity shooterNet = default, gunNet = default, roundNet = default;
        await Server.WaitPost(() =>
        {
            shooter = SSpawnAtPosition("CMUGunGameMarine", map.GridCoords);
            SEntMan.AddComponent<CMUGunGameComponent>(shooter);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, shooter);
            pistol = SSpawnAtPosition("CMWeaponPistolM1984", map.GridCoords);
            round = SSpawnAtPosition("CMCartridgePistol9mm", map.GridCoords);
            shooterNet = SEntMan.GetNetEntity(shooter);
            gunNet = SEntMan.GetNetEntity(pistol);
            roundNet = SEntMan.GetNetEntity(round);
        });
        await Pair.RunUntilSynced();

        await Client.WaitAssertion(() =>
        {
            var user = CEntMan.GetEntity(shooterNet);
            var gun = CEntMan.GetEntity(gunNet);
            var ammo = CEntMan.GetEntity(roundNet);
            var from = CEntMan.GetComponent<TransformComponent>(gun).Coordinates;
            Assert.That(CEntMan.HasComponent<CMUGunGameComponent>(user), Is.True);
            Client.System<SharedGunSystem>().Shoot((gun, CEntMan.GetComponent<GunComponent>(gun)),
                ammo, from, from.Offset(Vector2.UnitX), out _, user);
            Assert.That(CEntMan.EntityExists(ammo), Is.True);
            Assert.That(CEntMan.IsQueuedForDeletion(ammo), Is.False);
            Assert.That(CEntMan.HasComponent<ThrownItemComponent>(ammo), Is.False);
        });

        await Server.WaitAssertion(() =>
        {
            var guns = Server.System<SharedGunSystem>();
            var from = map.GridCoords;
            var projectiles = guns.Shoot((pistol, SComp<GunComponent>(pistol)), round,
                from, from.Offset(Vector2.UnitX), out _, shooter);
            Assert.That(projectiles, Has.Count.EqualTo(1));
            Assert.That(SEntMan.IsQueuedForDeletion(round), Is.True);
            Assert.That(SEntMan.HasComponent<ThrownItemComponent>(round), Is.False);
            Assert.That(SEntMan.HasComponent<CMUSpentCasingComponent>(round), Is.False);
            var sounds = SEntMan.EntityQuery<AudioComponent>().Select(a => a.FileName);
            Assert.That(sounds.Any(file => file.Contains("/Casings/")), Is.False);
        });
        await Pair.RunUntilSynced();
        await Server.WaitAssertion(() => Assert.That(SEntMan.EntityExists(round), Is.False));
        await Client.WaitAssertion(() => Assert.That(CEntMan.TryGetEntity(roundNet, out _), Is.False));
    }

    [Test]
    public async Task UnloadingAnArenaCylinderReturnsAllLiveRounds()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var shooter = SSpawnAtPosition("CMUGunGameMarine", map.GridCoords);
            SEntMan.AddComponent<CMUGunGameComponent>(shooter);
            var revolver = SSpawnAtPosition("RMCWeaponRevolverM44", map.GridCoords);
            var cylinder = SComp<RevolverAmmoProviderComponent>(revolver);
            var shots = new List<(EntityUid? Entity, IShootable Shootable)>();
            SEntMan.EventBus.RaiseLocalEvent(revolver, new TakeAmmoEvent(1, shots, map.GridCoords, shooter));
            Assert.That(shots, Has.Count.EqualTo(1));
            var spent = cylinder.AmmoSlots.Single(slot => slot != null)!.Value;
            Assert.That(SComp<CartridgeAmmoComponent>(spent).Spent, Is.True);
            var before = SEntMan.EntityQuery<CartridgeAmmoComponent>().Count(c => !c.Spent);
            Server.System<SharedGunSystem>().EmptyRevolver((revolver, cylinder), shooter);
            Assert.That(SEntMan.IsQueuedForDeletion(spent), Is.True);
            Assert.That(cylinder.Chambers, Is.All.Null);
            Assert.That(SEntMan.EntityQuery<CartridgeAmmoComponent>().Count(c => !c.Spent) - before,
                Is.EqualTo(cylinder.Capacity - 1));
        });
    }
}
