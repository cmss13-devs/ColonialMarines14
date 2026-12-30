using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Armor;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Inventory;

namespace Content.IntegrationTests.CMU14.Xenomorphs;

[TestFixture]
public sealed class CMUBullArmorTest : GameTest
{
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

            var armor = new CMGetArmorEvent(SlotFlags.OUTERCLOTHING);
            SEntMan.EventBus.RaiseLocalEvent(bull, ref armor);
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
