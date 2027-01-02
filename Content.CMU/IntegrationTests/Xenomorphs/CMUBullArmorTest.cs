#pragma warning disable RA0002 // Set the run stage directly, then use the normal collision and armor events.

using System.Numerics;
using Content.Shared._RMC14.Xenonids.Charge;
using Content.Shared.CMU14.Threats.Mobs.Xeno.Caste.Bull;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Armor;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Inventory;

namespace Content.IntegrationTests.CMU14.Xenomorphs;

[TestFixture]
public sealed class CMUBullArmorTest : GameTest
{
    private CMGetArmorEvent Armor(EntityUid bull)
    {
        var armor = new CMGetArmorEvent(SlotFlags.OUTERCLOTHING);
        SEntMan.EventBus.RaiseLocalEvent(bull, ref armor);
        return armor;
    }

    private void Impact(EntityUid bull, CMUXenoBullChargeMode mode, int stage)
    {
        var target = SSpawnAtPosition("CMMobHuman", Server.Transform(bull).Coordinates.Offset(Vector2.UnitX));
        SComp<CMUXenoBullChargeComponent>(bull).Mode = mode;
        var charge = SEntMan.EnsureComponent<ActiveXenoToggleChargingComponent>(bull);
        charge.Stage = stage;
        charge.Direction = DirectionFlag.East;
        var collision = new XenoToggleChargingCollideEvent((bull, charge));
        SEntMan.EventBus.RaiseLocalEvent(target, ref collision);
        if (stage > 0 && mode != CMUXenoBullChargeMode.Plow)
        {
            Assert.That(collision.Handled, Is.True);
            Assert.That(charge.Stage, Is.Zero);
        }
    }

    [TestCase(CMUXenoBullChargeMode.Plow, 8, 0)]
    [TestCase(CMUXenoBullChargeMode.Headbutt, 0, 0)]
    [TestCase(CMUXenoBullChargeMode.Headbutt, 1, 2)]
    [TestCase(CMUXenoBullChargeMode.Gore, 4, 10)]
    [TestCase(CMUXenoBullChargeMode.Headbutt, 8, 20)]
    [TestCase(CMUXenoBullChargeMode.Gore, 8, 20)]
    public async Task RearArmorScalesWithTheRunAndExpires(CMUXenoBullChargeMode mode, int stage, int bonus)
    {
        var map = await Pair.CreateTestMap();
        EntityUid bull = default;
        await Server.WaitAssertion(() =>
        {
            bull = SSpawnAtPosition("CMXenoBull", map.GridCoords);
            Assert.That(Armor(bull).RearArmor, Is.Zero);
            Impact(bull, mode, stage);
            Assert.That(Armor(bull).RearArmor, Is.EqualTo(bonus));
        });

        await Pair.RunSeconds(3.8f);
        await Server.WaitAssertion(() => Assert.That(Armor(bull).RearArmor, Is.EqualTo(bonus)));
        await Pair.RunSeconds(0.4f);
        await Server.WaitAssertion(() => Assert.That(Armor(bull).RearArmor, Is.Zero));
    }

    [Test]
    public async Task NewImpactReplacesProtectionWithoutStacking()
    {
        var map = await Pair.CreateTestMap();
        EntityUid bull = default;
        await Server.WaitAssertion(() =>
        {
            bull = SSpawnAtPosition("CMXenoBull", map.GridCoords);
            Impact(bull, CMUXenoBullChargeMode.Gore, 8);
        });
        await Pair.RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Impact(bull, CMUXenoBullChargeMode.Headbutt, 4);
            Assert.That(Armor(bull).RearArmor, Is.EqualTo(10));
        });
        await Pair.RunSeconds(2.5f);
        await Server.WaitAssertion(() => Assert.That(Armor(bull).RearArmor, Is.EqualTo(10)));
    }

    [Test]
    public async Task BullRearMatchesCrusherFrontOnlyWhenAttackedFromBehind()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var bull = SSpawnAtPosition("CMXenoBull", map.GridCoords);
            var crusher = SSpawnAtPosition("RMCXenoCrusher", map.GridCoords);
            var transform = Server.System<SharedTransformSystem>();
            transform.SetWorldRotationNoLerp(bull, Vector2.UnitY.ToWorldAngle());
            transform.SetWorldRotationNoLerp(crusher, Vector2.UnitY.ToWorldAngle());

            Impact(bull, CMUXenoBullChargeMode.Gore, 8);
            var armor = Armor(bull);
            Assert.That(armor.XenoArmor + armor.RearArmor, Is.EqualTo(35));
            Assert.That(armor.XenoArmor + armor.FrontalArmor, Is.EqualTo(30));
            Assert.That(armor.XenoArmor + armor.SideArmor, Is.EqualTo(15));
            Assert.That(armor.ExplosionArmor, Is.EqualTo(40));

            float Hit(EntityUid xeno, Vector2? direction)
            {
                EntityUid? source = direction is { } offset ? SSpawnAtPosition(null, map.GridCoords.Offset(offset)) : null;
                var hit = new DamageModifyEvent(new DamageSpecifier { DamageDict = { ["Piercing"] = 150 } }, origin: source);
                SEntMan.EventBus.RaiseLocalEvent(xeno, hit);
                return hit.Damage.GetTotal().Float();
            }

            var rear = Hit(bull, -Vector2.UnitY);
            var front = Hit(bull, Vector2.UnitY);
            var side = Hit(bull, Vector2.UnitX);
            Assert.That(rear, Is.EqualTo(Hit(crusher, Vector2.UnitY)));
            Assert.That(rear, Is.LessThan(front));
            Assert.That(front, Is.LessThan(side));
            Assert.That(side, Is.EqualTo(Hit(bull, -Vector2.UnitX)));
            Assert.That(side, Is.EqualTo(Hit(bull, null)));
            transform.SetWorldRotationNoLerp(bull, Vector2.UnitX.ToWorldAngle());
            Assert.That(Hit(bull, -Vector2.UnitX), Is.EqualTo(rear));
        });
    }
}
