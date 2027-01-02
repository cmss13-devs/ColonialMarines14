#pragma warning disable RA0002 // Inspect and stock the Alchemist directly, then use the real action and firing paths.

using System.Linq;
using System.Numerics;
using Content.Client.CMU14.Xenomorphs.Alchemist;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.BlurredVision;
using Content.Shared._RMC14.Body;
using Content.Shared._RMC14.Medical.Scanner;
using Content.Shared._RMC14.Xenonids.Alchemist;
using Content.Shared.Actions.Components;
using Content.Shared.CMU14.Weapons.Safety;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;

namespace Content.IntegrationTests.CMU14.Xenomorphs;

[TestFixture]
public sealed class CMUAlchemistEffectsTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task AlchemistWalksAndSprintsTwentyPercentFasterThanSpitter()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var movement = Server.System<MovementSpeedModifierSystem>();
            MovementSpeedModifierComponent Spawn(string prototype)
            {
                var uid = SSpawnAtPosition(prototype, map.GridCoords);
                movement.RefreshMovementSpeedModifiers((uid, null));
                return SComp<MovementSpeedModifierComponent>(uid);
            }

            var spitter = Spawn("CMXenoSpitter");
            var alchemist = Spawn("CMXenoSpitterAlchemist");
            Assert.That(spitter.BaseWalkSpeed, Is.EqualTo(2f));
            Assert.That(spitter.BaseSprintSpeed, Is.EqualTo(3.5f));
            Assert.That(alchemist.BaseWalkSpeed, Is.EqualTo(2.4f));
            Assert.That(alchemist.BaseSprintSpeed, Is.EqualTo(4.2f));
            Assert.That(alchemist.CurrentWalkSpeed, Is.EqualTo(1.2f * spitter.CurrentWalkSpeed).Within(0.0001f));
            Assert.That(alchemist.CurrentSprintSpeed, Is.EqualTo(1.2f * spitter.CurrentSprintSpeed).Within(0.0001f));
        });
    }

    private void Inject(EntityUid patient, EntityCoordinates at, int red, int green, int blue)
    {
        var xeno = SSpawnAtPosition("CMXenoSpitterAlchemist", at);
        var stock = SComp<XenoAlchemistComponent>(xeno);
        stock.Sagunine = red;
        stock.Cholinine = green;
        stock.Noctine = blue;
        var action = SSpawnAtPosition(null, at);
        var ev = new XenoTailInjectionActionEvent
        {
            Performer = xeno,
            Target = patient,
            Action = (action, SEntMan.EnsureComponent<ActionComponent>(action)),
        };
        SEntMan.EventBus.RaiseLocalEvent(xeno, ev);
        Assert.That(ev.Handled, Is.True);
        SEntMan.DeleteEntity(action);
        SEntMan.DeleteEntity(xeno);
    }

    [TestCase(false, 4)]
    [TestCase(true, 3)]
    public async Task OnlyPatientSeesDelayedImagesUntilChemicalClears(bool triple, int delay)
    {
        var map = await Pair.CreateTestMap();
        EntityUid patient = default;
        EntityUid scanner = default;
        NetEntity patientNet = default;
        NetEntity floorItem = default;
        NetEntity bystander = default;

        void CheckScan()
        {
            var scan = Server.System<HealthScannerSystem>().BuildStateForViewer(scanner, patient, patient);
            Assert.That(scan.UnknownChemicals, Is.True);
            Assert.That(scan.KnownChemicals, Is.Empty);
        }

        int ImageCount()
        {
            Client.System<CMUAlchemistHallucinationSystem>().FrameUpdate(0);
            var count = 0;
            var images = CEntMan.EntityQueryEnumerator<MetaDataComponent>();
            while (images.MoveNext(out var uid, out var meta))
            {
                if (meta.EntityPrototype?.ID != "clientsideclone")
                    continue;
                Assert.That(CEntMan.HasComponent<MobStateComponent>(uid), Is.False);
                Assert.That(CEntMan.HasComponent<PhysicsComponent>(uid), Is.False);
                count++;
            }
            return count;
        }

        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = -2; x <= 3; x++)
            for (var y = -2; y <= 2; y++)
                maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            var at = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            patient = SSpawnAtPosition("CMMobHuman", at);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, patient);
            patientNet = SEntMan.GetNetEntity(patient);
            var other = SSpawnAtPosition("CMMobHuman", at.Offset(new Vector2(0, 2)));
            bystander = SEntMan.GetNetEntity(other);
            floorItem = SEntMan.GetNetEntity(SSpawnAtPosition("RMCFlashlight", at.Offset(Vector2.UnitX)));
            scanner = SEntMan.Spawn("CMHealthAnalyzer", MapCoordinates.Nullspace);
            Inject(patient, at.Offset(-Vector2.UnitX), triple ? 5 : 0, triple ? 5 : 0, 10);

            var effects = SComp<CMUAlchemistEffectsComponent>(patient);
            var start = triple ? effects.XenosterineOnset : effects.NoctineOnset;
            Assert.That(start - SGameTiming.CurTime, Is.EqualTo(TimeSpan.FromSeconds(delay)));
            Assert.That(effects.SendOnlyToOwner, Is.True);
            CheckScan();
        });

        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<CMUAlchemistEffectsComponent>(CEntMan.GetEntity(patientNet)), Is.True);
            Assert.That(CEntMan.HasComponent<CMUAlchemistEffectsComponent>(CEntMan.GetEntity(bystander)), Is.False);
            Assert.That(ImageCount(), Is.Zero);
            Assert.That(CComp<SpriteComponent>(CEntMan.GetEntity(floorItem)).Visible, Is.True);
        });

        await Pair.RunSeconds(delay);
        var sawPounce = false;
        for (var i = 0; i < 16; i++)
        {
            await Pair.RunSeconds(0.1f);
            await Client.WaitAssertion(() =>
            {
                var count = ImageCount();
                Assert.That(count, Is.InRange(1, 2));
                Assert.That(CComp<SpriteComponent>(CEntMan.GetEntity(floorItem)).Visible, Is.False);
                sawPounce |= count == 2;
            });
        }
        Assert.That(sawPounce, Is.True);

        await Server.WaitAssertion(() =>
        {
            CheckScan();
            Assert.That(SEntMan.EntityQuery<MetaDataComponent>().Any(m => m.EntityPrototype?.ID == "clientsideclone"), Is.False);
            Server.System<SharedRMCBloodstreamSystem>().RemoveBloodstreamToxins(patient, 30);
        });
        await Pair.RunSeconds(0.5f);
        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<CMUAlchemistEffectsComponent>(CEntMan.GetEntity(patientNet)), Is.False);
            Client.System<CMUAlchemistHallucinationSystem>().FrameUpdate(0);
            Assert.That(CComp<SpriteComponent>(CEntMan.GetEntity(floorItem)).Visible, Is.True);
        });
        await Pair.RunTicksSync(2);
        await Client.WaitAssertion(() => Assert.That(ImageCount(), Is.Zero));
    }

    [Test]
    public async Task OtherMixturesAffectHandlingWithoutHallucinations()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var at = map.GridCoords;
            EntityUid Dose(int red, int green, int blue)
            {
                var uid = SSpawnAtPosition("CMMobHuman", at);
                Inject(uid, at.Offset(-Vector2.UnitX), red, green, blue);
                if (SEntMan.TryGetComponent<CMUAlchemistEffectsComponent>(uid, out var effects))
                {
                    Assert.That(effects.NoctineUntil, Is.EqualTo(TimeSpan.Zero));
                    Assert.That(effects.XenosterineUntil, Is.EqualTo(TimeSpan.Zero));
                }
                return uid;
            }

            var now = SGameTiming.CurTime;
            Assert.That(SComp<CMUAlchemistEffectsComponent>(Dose(20, 0, 0)).SagunineUntil - now, Is.EqualTo(TimeSpan.FromSeconds(14)));
            Assert.That(SComp<CMUAlchemistEffectsComponent>(Dose(4, 4, 0)).PyrinineUntil, Is.GreaterThan(now));
            Assert.That(SComp<CMUAlchemistEffectsComponent>(Dose(0, 4, 4)).CrynineUntil, Is.GreaterThan(now));
            Assert.That(SEntMan.HasComponent<RMCBlindedComponent>(Dose(4, 0, 4)), Is.True);

            var shooter = Dose(0, 8, 0);
            var gun = SSpawnAtPosition("WeaponSMGM63", at);
            var mag = SSpawnAtPosition("CMMagazineSMGM63", at);
            Assert.That(Server.System<ItemSlotsSystem>().TryInsert(gun, SharedGunSystem.MagazineSlot, mag, null), Is.True);
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(shooter, gun), Is.True);
            Server.System<CMUGunSafetySystem>().SetSafety(gun, false, playSound: false);
            var stats = SComp<GunComponent>(gun);
            var baseRate = stats.FireRateModified;
            var shot = Server.System<SharedGunSystem>().AttemptShoot((gun, stats), shooter, at.Offset(new Vector2(6, 0)));
            Assert.That(shot, Has.Count.EqualTo(1));
            Assert.That((stats.NextFire - now).TotalSeconds, Is.EqualTo(1.3 / baseRate).Within(0.0001));
            Assert.That(stats.FireRateModified, Is.EqualTo(baseRate));
        });
    }
}
