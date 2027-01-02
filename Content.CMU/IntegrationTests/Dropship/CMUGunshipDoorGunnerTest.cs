using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Dropship.AttachmentPoint;
using Content.Shared._RMC14.Dropship.Utility.Components;
using Content.Shared._RMC14.Emplacements;
using Content.Shared._RMC14.Marines.Skills;
using Content.Shared._RMC14.Weapons.Ranged.Battery;
using Content.Shared.CMU14.Dropship.AttachmentPoint;
using Content.Shared.CMU14.Emplacements;
using Content.Shared.Buckle;
using Content.Shared.CombatMode;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.CMU14.Dropship;

[TestFixture]
public sealed class CMUGunshipDoorGunnerTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task RotatingAnOccupiedMountCannotSwingTheOperatorOffTheDeck()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var transforms = Server.System<SharedTransformSystem>();
            transforms.SetLocalRotation(map.Grid, Angle.FromDegrees(90));
            var origin = new EntityCoordinates(map.Grid, 0.5f, 0.8f);
            var gun = SSpawnAtPosition("CMUM2CDoorGunDropship", origin);
            var user = SSpawnAtPosition("CMMobHuman", origin);
            SEntMan.EnsureComponent<Content.Shared._RMC14.Dropship.DropshipComponent>(map.Grid);
            var mounts = Server.System<SharedWeaponMountSystem>();
            var mount = SComp<WeaponMountComponent>(gun);
            mounts.SetRotationLocked((gun, mount), false);
            var buckle = Server.System<SharedBuckleSystem>();
            transforms.SetLocalRotation(gun, Angle.Zero);
            Assert.That(buckle.TryBuckle(user, user, gun), Is.False, "The seat is over empty space.");
            transforms.SetLocalRotation(gun, Angle.FromDegrees(180));
            Assert.That(buckle.TryBuckle(user, user, gun), Is.True);
            var safePosition = transforms.GetWorldPosition(user);
            mounts.RotateMount((gun, mount), user, 180);
            Assert.That(Vector2.Distance(transforms.GetWorldPosition(user), safePosition), Is.LessThan(0.001f));
        });
    }

    [Test]
    public async Task RotatingAMountOnARotatedDeckUsesOnlyTheRequestedTurn()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var transforms = Server.System<SharedTransformSystem>();
            transforms.SetLocalRotation(map.Grid, Angle.FromDegrees(90));
            var gun = SSpawnAtPosition("CMUM2CDoorGunDropship", map.GridCoords);
            var mount = SComp<WeaponMountComponent>(gun);
            var initial = transforms.GetWorldRotation(gun);
            var mounts = Server.System<SharedWeaponMountSystem>();
            mounts.RotateMount((gun, mount), null, 45);
            var expected = (initial + Angle.FromDegrees(45)).ToWorldVec();
            Assert.That(Vector2.Distance(transforms.GetWorldRotation(gun).ToWorldVec(), expected), Is.LessThan(0.001f));
            mounts.SetRotationLocked((gun, mount), true);
            mounts.RotateMount((gun, mount), null, 90);
            Assert.That(Vector2.Distance(transforms.GetWorldRotation(gun).ToWorldVec(), expected), Is.LessThan(0.001f));
        });
    }

    [Test]
    public async Task SeatedOperatorRequiresCombatModeAndLosesControlOnDismount()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var gun = SEntMan.SpawnEntity("CMUM2CDoorGunDropship", map.GridCoords);
            var user = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            var aim = SEntMan.System<CMUDoorGunAimSystem>();
            var buckle = SEntMan.System<SharedBuckleSystem>();
            var transforms = SEntMan.System<SharedTransformSystem>();
            var combat = SEntMan.System<SharedCombatModeSystem>();
            combat.SetInCombatMode(user, false);
            Assert.That(aim.TryGetMount(user, out _, out _), Is.False);
            Assert.That(buckle.TryBuckle(user, user, gun), Is.True);
            Assert.That(combat.IsInCombatMode(user), Is.False);
            Assert.That(aim.TryGetMount(user, out _, out _), Is.False);
            combat.SetInCombatMode(user, true);
            Assert.That(aim.TryGetMount(user, out var controlled, out _), Is.True);
            Assert.That(controlled, Is.EqualTo(gun));

            var position = transforms.GetWorldPosition(gun);
            var forward = transforms.GetWorldRotation(gun).ToWorldVec();
            Assert.That(aim.TryGetAimOffset(gun, new EntityCoordinates(map.MapUid, position + forward * 5), out _), Is.True);
            Assert.That(aim.TryGetAimOffset(gun, new EntityCoordinates(map.MapUid, position - forward * 5), out _), Is.False);
            combat.SetInCombatMode(user, false);
            Assert.That(aim.TryGetMount(user, out _, out _), Is.False);
            combat.SetInCombatMode(user, true);
            buckle.Unbuckle(user, user);
            Assert.That(aim.TryGetMount(user, out _, out _), Is.False);
        });
    }

    [Test]
    public async Task HeldDoorRejectsClosingOnServerAndClientUntilReleased()
    {
        var map = await Pair.CreateTestMap();
        EntityUid door = default;
        NetEntity doorNet = default;
        await Server.WaitAssertion(() =>
        {
            var user = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, user);
            door = SEntMan.SpawnEntity(null, map.GridCoords);
            var held = SEntMan.AddComponent<GunshipDoorGunnerHeldOpenComponent>(door);
            held.HeldOpen = true;
            SEntMan.Dirty(door, held);
            doorNet = SEntMan.GetNetEntity(door);
            AssertClosingCancelled(SEntMan, door, true);
        });

        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() => AssertClosingCancelled(CEntMan, CEntMan.GetEntity(doorNet), true));

        await Server.WaitAssertion(() =>
        {
            var held = SEntMan.GetComponent<GunshipDoorGunnerHeldOpenComponent>(door);
            held.HeldOpen = false;
            SEntMan.Dirty(door, held);
            AssertClosingCancelled(SEntMan, door, false);
        });

        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() => AssertClosingCancelled(CEntMan, CEntMan.GetEntity(doorNet), false));
    }

    private static void AssertClosingCancelled(IEntityManager entities, EntityUid door, bool expected)
    {
        var closing = new BeforeDoorClosedEvent(false);
        entities.EventBus.RaiseLocalEvent(door, closing);
        Assert.That(closing.Cancelled, Is.EqualTo(expected));
        var autoClose = new BeforeDoorAutoCloseEvent();
        entities.EventBus.RaiseLocalEvent(door, autoClose);
        Assert.That(autoClose.Cancelled, Is.EqualTo(expected));
    }
}
