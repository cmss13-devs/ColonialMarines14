using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Actions;
using Content.Shared._RMC14.Actions;
using Content.Shared._RMC14.Xenonids.Alchemist;
using Content.Shared._RMC14.Armor;
using Content.Shared._RMC14.Stun;
using Content.Shared.Damage;
using Content.Shared.Projectiles;
using Content.Shared.StatusEffectNew;
using Content.Shared.Stunnable;

namespace Content.IntegrationTests.CMU14.Xenomorphs;

[TestFixture]
public sealed class CMUXenoBalanceTest : GameTest
{
    [TestCase("CMXenoSpitter", "XenoSpitProjectile", 15)]
    [TestCase("CMXenoSpitter", "XenoChargedSpitProjectile", 15)]
    [TestCase("CMXenoQueen", "XenoChargedSpitProjectile", 10)]
    [TestCase("RMCXenoSentinelToxic", "XenoToxicSpitProjectile", 5)]
    public async Task SpitPiercingDependsOnTheShooter(string caste, string projectile, int piercing)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var shooter = SSpawnAtPosition(caste, map.GridCoords);
            var spit = SSpawnAtPosition(projectile, map.GridCoords);
            SComp<ProjectileComponent>(spit).Shooter = shooter;
            var ev = new CMGetArmorPiercingEvent(SSpawnAtPosition("CMMobHuman", map.GridCoords));
            SEntMan.EventBus.RaiseLocalEvent(spit, ref ev);
            Assert.That(ev.Piercing, Is.EqualTo(piercing));
        });
    }

    [Test]
    public async Task KingClawPenetration()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var king = SSpawnAtPosition("RMCXenoKing", map.GridCoords);
            var ev = new CMGetArmorPiercingEvent(SSpawnAtPosition("CMMobHuman", map.GridCoords));
            SEntMan.EventBus.RaiseLocalEvent(king, ref ev);
            Assert.That(ev.Piercing, Is.EqualTo(100));
        });
    }

    [Test]
    public async Task AlchemistCanMoveWhilePreparingChemicals()
    {
        var map = await Pair.CreateTestMap();
        EntityUid alchemist = default;
        await Server.WaitAssertion(() =>
        {
            alchemist = SSpawnAtPosition("CMXenoSpitterAlchemist", map.GridCoords);
            var action = Server.System<SharedRMCActionsSystem>()
                .GetActionsWithEvent<XenoProduceChemicalActionEvent>(alchemist).Single();
            var ev = new XenoProduceChemicalActionEvent();
            Server.System<SharedActionsSystem>().PerformAction(alchemist, action, ev);
            Assert.That(ev.Handled, Is.True);
        });
        await Pair.RunTicksSync(2);
        await Server.WaitPost(() =>
            Server.System<SharedTransformSystem>().SetCoordinates(alchemist, map.GridCoords.Offset(Vector2.UnitX)));
        await Pair.RunTicksSync(SGameTiming.TickRate);
        await Server.WaitAssertion(() =>
        {
            var supply = SComp<XenoAlchemistComponent>(alchemist);
            Assert.That(supply.Producing, Is.False);
            Assert.That(supply.Sagunine, Is.EqualTo(8));
        });
    }

    [Test]
    public async Task ShotgunRecoveryRampsOnlyOnSuccessfulStunsAndResetsAfterTenSeconds()
    {
        var map = await Pair.CreateTestMap();
        EntityUid target = default;
        TimeSpan until = default;
        TimeSpan reset = default;

        bool Shoot(string ammo)
        {
            var shot = SSpawnAtPosition(ammo, Server.Transform(target).Coordinates);
            var hit = new ProjectileHitEvent(new DamageSpecifier(SComp<ProjectileComponent>(shot).Damage), target);
            SEntMan.EventBus.RaiseLocalEvent(shot, ref hit);
            SEntMan.DeleteEntity(shot);
            return Server.System<StatusEffectsSystem>().HasStatusEffect(target, SharedStunSystem.ParalyzeId);
        }

        await Server.WaitAssertion(() =>
        {
            target = SSpawnAtPosition("CMXenoRunner", map.GridCoords);
            Assert.That(Shoot("CMPelletShotgunBuckshot"), Is.True);
            var recovery = SComp<CMUShotgunRecoveryComponent>(target);
            Assert.That(recovery.Duration.TotalSeconds, Is.EqualTo(0.5));
            until = recovery.Until;
            reset = recovery.ResetAt;
            Assert.That(reset - SGameTiming.CurTime, Is.EqualTo(TimeSpan.FromSeconds(10)));
        });
        await Pair.RunSeconds(1.6f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SGameTiming.CurTime, Is.LessThan(until));
            Assert.That(Shoot("CMPelletShotgunSlug"), Is.False);
            var recovery = SComp<CMUShotgunRecoveryComponent>(target);
            Assert.That(recovery.Until, Is.EqualTo(until));
            Assert.That(recovery.ResetAt, Is.EqualTo(reset));
        });

        foreach (var duration in new[] { 0.75, 1, 1.25, 1.25 })
        {
            await Pair.RunSeconds(3);
            await Server.WaitAssertion(() =>
            {
                Assert.That(Shoot("CMPelletShotgunSlug"), Is.True);
                var recovery = SComp<CMUShotgunRecoveryComponent>(target);
                Assert.That(recovery.Duration.TotalSeconds, Is.EqualTo(duration));
                Assert.That((recovery.Until - SGameTiming.CurTime).TotalSeconds, Is.EqualTo(1 + duration).Within(0.02));
            });
        }

        await Pair.RunSeconds(10.1f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Shoot("CMPelletShotgunBuckshot"), Is.True);
            Assert.That(SComp<CMUShotgunRecoveryComponent>(target).Duration.TotalSeconds, Is.EqualTo(0.5));
        });
    }
}
