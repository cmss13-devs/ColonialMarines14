using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Actions;
using Content.Shared._RMC14.Actions;
using Content.Shared._RMC14.Xenonids.Alchemist;
using Content.Shared._RMC14.Armor;
using Content.Shared._RMC14.Marines;
using Content.Shared._RMC14.Marines.Skills;
using Content.Shared._RMC14.Projectiles;
using Content.Shared._RMC14.Shields;
using Content.Shared._RMC14.Slow;
using Content.Shared._RMC14.Stun;
using Content.Shared._RMC14.Tackle;
using Content.Shared._RMC14.Xenonids.Energy;
using Content.Shared._RMC14.Xenonids.Flurry;
using Content.Shared._RMC14.Xenonids.Hedgehog;
using Content.Shared._RMC14.Xenonids.Projectile.Spit;
using Content.Shared._RMC14.Xenonids.Projectile.Spit.Charge;
using Content.Shared._RMC14.Xenonids.Projectile.Spit.Slowing;
using Content.Shared._RMC14.Xenonids.Projectile.Spit.Standard;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Projectiles;
using Content.Shared.StatusEffectNew;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Melee;

namespace Content.IntegrationTests.CMU14.Xenomorphs;

[TestFixture]
public sealed class CMUXenoBalanceTest : GameTest
{
    private void Perform<T>(EntityUid xeno, T ev) where T : BaseActionEvent
    {
        var action = Server.System<SharedRMCActionsSystem>().GetActionsWithEvent<T>(xeno).Single();
        Server.System<SharedActionsSystem>().PerformAction(xeno, action, ev);
        Assert.That(ev.Handled, Is.True, typeof(T).Name);
    }

    private int Armor(EntityUid xeno)
    {
        var armor = new CMGetArmorEvent(SlotFlags.OUTERCLOTHING);
        SEntMan.EventBus.RaiseLocalEvent(xeno, ref armor);
        return armor.XenoArmor;
    }

    [TestCase(false, 0.85f)]
    [TestCase(true, 0.75f)]
    public async Task LurkerClawSpeedDoesNotChangeTackleTiming(bool tackle, float rate)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var lurker = SSpawnAtPosition("CMXenoLurker", map.GridCoords);
            var marine = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(Vector2.UnitX * 0.8f));
            SEntMan.EnsureComponent<MarineComponent>(marine);
            Assert.That(Armor(lurker), Is.EqualTo(10));
            Server.System<SharedCombatModeSystem>().SetInCombatMode(lurker, true);
            var melee = Server.System<SharedMeleeWeaponSystem>();
            var claws = SComp<MeleeWeaponComponent>(lurker);
            Assert.That(claws.Damage.GetTotal().Float(), Is.EqualTo(35));
            var success = tackle
                ? melee.AttemptDisarmAttack(lurker, lurker, claws, marine)
                : melee.AttemptLightAttack(lurker, lurker, claws, marine);

            Assert.That(success, Is.True);
            Assert.That(SEntMan.HasComponent<TackledRecentlyByComponent>(marine), Is.EqualTo(tackle));
            Assert.That((claws.NextAttack - SGameTiming.CurTime).TotalSeconds, Is.EqualTo(1f / rate).Within(0.001));
        });
    }

    [TestCase("CMXenoLurker")]
    [TestCase("RMCXenoLurkerVampire")]
    public async Task LurkerMarineDragStacksWithTheStandardPullPenalty(string caste)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var lurker = SSpawnAtPosition(caste, map.GridCoords);
            var marine = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            SEntMan.EnsureComponent<MarineComponent>(marine);
            Server.System<MovementSpeedModifierSystem>().RefreshMovementSpeedModifiers((lurker, null));
            var speed = SComp<MovementSpeedModifierComponent>(lurker);
            var sprint = speed.CurrentSprintSpeed;
            Assert.That(Server.System<PullingSystem>().TryStartPull(lurker, marine), Is.True);
            // PullerComponent applies 0.95 on top of the caste's 0.60.
            Assert.That(speed.CurrentSprintSpeed, Is.EqualTo(sprint * 0.57f).Within(0.001f));
        });
    }

    private TimeSpan? HitWithSlowingSpit(EntityUid sentinel, EntityUid marine)
    {
        var target = Server.Transform(sentinel).Coordinates.Offset(Vector2.UnitX);
        Perform(sentinel, new XenoSlowingSpitActionEvent { Target = target });
        var spit = SEntMan.AllEntities<ProjectileComponent>().Single(p => p.Comp.Shooter == sentinel);
        var hit = new ProjectileHitEvent(new DamageSpecifier(), marine);
        SEntMan.EventBus.RaiseLocalEvent(spit.Owner, ref hit);
        SEntMan.DeleteEntity(spit.Owner);
        var status = Server.System<StatusEffectsSystem>();
        if (!status.HasStatusEffect(marine, SharedStunSystem.ParalyzeId))
            return null;

        Assert.That(status.TryGetTime(marine, SharedStunSystem.ParalyzeId, out var effect), Is.True);
        Assert.That(effect.EndEffectTime, Is.Not.Null);
        return effect.EndEffectTime - SGameTiming.CurTime;
    }

    private void EquipHardArmor(EntityUid marine)
    {
        var armor = SSpawnAtPosition("CMArmorRiot", Server.Transform(marine).Coordinates);
        Assert.That(Server.System<InventorySystem>().TryEquip(marine, armor, "outerClothing",
            silent: true, force: true), Is.True);
    }

    [Test]
    public async Task SentinelCanKnockDownHardArmorOnTheFourthSpitAtNormalCadence()
    {
        var map = await Pair.CreateTestMap();
        EntityUid sentinel = default, marine = default;
        await Server.WaitAssertion(() =>
        {
            sentinel = SSpawnAtPosition("CMXenoSentinel", map.GridCoords);
            marine = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            EquipHardArmor(marine);
        });

        for (var hit = 1; hit < 4; hit++)
        {
            await Server.WaitAssertion(() =>
            {
                Assert.That(HitWithSlowingSpit(sentinel, marine), Is.Null);
                Assert.That(SEntMan.HasComponent<RMCSuperSlowdownComponent>(marine), Is.True);
                Assert.That(SComp<CMUSentinelSpitMarkComponent>(marine).Hits, Is.EqualTo(hit));
            });
            await Pair.RunSeconds(2.1f);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(HitWithSlowingSpit(sentinel, marine), Is.EqualTo(TimeSpan.FromSeconds(1)));
            var mark = SComp<CMUSentinelSpitMarkComponent>(marine);
            Assert.That(mark.Hits, Is.Zero);
            Assert.That(mark.ProtectedUntil - SGameTiming.CurTime, Is.EqualTo(TimeSpan.FromSeconds(7)));
        });
    }

    [Test]
    public async Task SentinelsShareProgressAndRecoveryOnlyOnTheStruckTarget()
    {
        var map = await Pair.CreateTestMap();
        EntityUid first = default, second = default, marine = default, other = default;
        await Server.WaitAssertion(() =>
        {
            first = SSpawnAtPosition("CMXenoSentinel", map.GridCoords);
            second = SSpawnAtPosition("CMXenoSentinel", map.GridCoords);
            marine = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            other = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            EquipHardArmor(marine);
            EquipHardArmor(other);
        });

        for (var hit = 1; hit < 4; hit++)
        {
            await Server.WaitAssertion(() =>
            {
                Assert.That(HitWithSlowingSpit(first, marine), Is.Null);
                Assert.That(HitWithSlowingSpit(second, other), Is.Null);
                Assert.That(SComp<CMUSentinelSpitMarkComponent>(other).Hits, Is.EqualTo(hit));
            });
            await Pair.RunSeconds(2.1f);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(HitWithSlowingSpit(second, marine), Is.EqualTo(TimeSpan.FromSeconds(1)));
            // A simultaneous hit cannot start a new count during the knockdown.
            Assert.That(HitWithSlowingSpit(first, marine), Is.EqualTo(TimeSpan.FromSeconds(1)));
            Assert.That(SComp<CMUSentinelSpitMarkComponent>(marine).Hits, Is.Zero);
        });

        await Pair.RunSeconds(2.1f);
        await Server.WaitAssertion(() =>
        {
            // The first hit on the other target is over eight seconds old, even though the third is recent.
            Assert.That(HitWithSlowingSpit(first, other), Is.Null);
            var mark = SComp<CMUSentinelSpitMarkComponent>(other);
            Assert.That(mark.Hits, Is.EqualTo(1));
            Assert.That(mark.ExpiresAt - SGameTiming.CurTime, Is.EqualTo(TimeSpan.FromSeconds(8)));
            Assert.That(HitWithSlowingSpit(second, marine), Is.Null);
            Assert.That(SComp<CMUSentinelSpitMarkComponent>(marine).Hits, Is.Zero);
        });

        await Pair.RunSeconds(4.4f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(HitWithSlowingSpit(first, marine), Is.Null);
            Assert.That(SComp<CMUSentinelSpitMarkComponent>(marine).Hits, Is.Zero);
        });

        await Pair.RunSeconds(0.8f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(HitWithSlowingSpit(second, marine), Is.Null);
            Assert.That(SComp<CMUSentinelSpitMarkComponent>(marine).Hits, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task SentinelSpitPreservesUnarmoredKnockdownAndEnduranceImmunity()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var sentinel = SSpawnAtPosition("CMXenoSentinel", map.GridCoords);
            var unarmored = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            Assert.That(HitWithSlowingSpit(sentinel, unarmored), Is.EqualTo(TimeSpan.FromSeconds(3.5)));
            Assert.That(SEntMan.HasComponent<CMUSentinelSpitMarkComponent>(unarmored), Is.False);

            var veteran = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            EquipHardArmor(veteran);
            Server.System<SkillsSystem>().SetSkill(veteran, "RMCSkillEndurance", 5);
            Assert.That(HitWithSlowingSpit(sentinel, veteran), Is.Null);
            Assert.That(SEntMan.HasComponent<CMUSentinelSpitMarkComponent>(veteran), Is.False);
            Assert.That(SEntMan.HasComponent<RMCSuperSlowdownComponent>(veteran), Is.False);
        });
    }

    [Test]
    public async Task VampireFlurryHealsOnContact()
    {
        var map = await Pair.CreateTestMap();
        EntityUid vampire = default;
        await Server.WaitAssertion(() =>
        {
            Server.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            var start = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            vampire = SSpawnAtPosition("RMCXenoLurkerVampire", start);
            var thresholds = Server.System<MobThresholdSystem>();
            Assert.That(thresholds.GetThresholdForState(vampire, MobState.Critical).Float(), Is.EqualTo(450));
            Assert.That(thresholds.GetThresholdForState(vampire, MobState.Dead).Float(), Is.EqualTo(550));
            Assert.That(SComp<MeleeWeaponComponent>(vampire).Damage.GetTotal().Float(), Is.EqualTo(36));
            var damage = Server.System<DamageableSystem>();
            damage.TryChangeDamage(vampire,
                new DamageSpecifier { DamageDict = new() { ["Blunt"] = 60 } }, ignoreResistances: true);
            var target = start.Offset(Vector2.UnitX);
            var marine = SSpawnAtPosition("CMMobHuman", target);
            SEntMan.EnsureComponent<MarineComponent>(marine);
            Perform(vampire, new XenoFlurryActionEvent { Target = target });
            Assert.That(damage.GetTotalDamage(marine).Float(), Is.Positive);
        });

        await Pair.RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<DamageableSystem>().GetTotalDamage(vampire).Float(), Is.EqualTo(20).Within(0.05)));
    }

    [Test]
    public async Task HedgehogArmorAndSpikeShieldUseExistingShardCosts()
    {
        var map = await Pair.CreateTestMap();
        EntityUid hog = default;
        await Server.WaitAssertion(() =>
        {
            hog = SSpawnAtPosition("RMCXenoRavagerHedgehog", map.GridCoords);
            var energy = SComp<XenoEnergyComponent>(hog);
            Assert.That(Armor(hog), Is.EqualTo(30));
            Server.System<XenoEnergySystem>().AddEnergy((hog, energy), 300);
            Assert.That(Armor(hog), Is.EqualTo(45));
            Perform(hog, new ActionXenoSpikeShieldEvent());
            Assert.That(energy.Current, Is.EqualTo(150));
            Assert.That(SComp<XenoShieldComponent>(hog).Active, Is.True);
        });

        await Pair.RunSeconds(2.8f);
        await Server.WaitAssertion(() => Assert.That(SComp<XenoShieldComponent>(hog).Active, Is.True));
        await Pair.RunSeconds(0.4f);
        await Server.WaitAssertion(() => Assert.That(SComp<XenoShieldComponent>(hog).Active, Is.False));
    }

    [TestCase(false, 23)]
    [TestCase(true, 35)]
    public async Task SpitterFiresCasteSpecificAcid(bool charged, int damage)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var spitter = SSpawnAtPosition("CMXenoSpitter", map.GridCoords);
            if (charged)
                Perform(spitter, new XenoChargeSpitActionEvent());

            Perform(spitter, new XenoSpitActionEvent { Target = map.GridCoords.Offset(Vector2.UnitX * 7) });
            var shot = SEntMan.AllEntities<ProjectileComponent>().Single(p => p.Comp.Shooter == spitter);
            Assert.That(shot.Comp.Damage.GetTotal().Float(), Is.EqualTo(damage));
            Assert.That(SComp<ProjectileMaxRangeComponent>(shot.Owner).Max, Is.EqualTo(7));
            var piercing = new CMGetArmorPiercingEvent(SSpawnAtPosition("CMMobHuman", map.GridCoords));
            SEntMan.EventBus.RaiseLocalEvent(shot.Owner, ref piercing);
            Assert.That(piercing.Piercing, Is.EqualTo(15));
        });
    }

    [TestCase("CMXenoSpitter", "XenoSpitProjectile", 15)]
    [TestCase("CMXenoSpitter", "XenoChargedSpitProjectile", 15)]
    [TestCase("CMXenoQueen", "XenoChargedSpitProjectile", 10)]
    [TestCase("CMXenoQueen", "XenoQueenSpitProjectile", 10)]
    [TestCase("RMCXenoSentinelToxic", "XenoToxicSpitProjectile", 5)]
    public async Task SpitPiercingDependsOnTheShooter(string caste, string projectile, int piercing)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var shooter = SSpawnAtPosition(caste, map.GridCoords);
            var spit = SSpawnAtPosition(projectile, map.GridCoords);
            SComp<ProjectileComponent>(spit).Shooter = shooter;
            if (projectile == "XenoQueenSpitProjectile")
            {
                Assert.That(SComp<ProjectileComponent>(spit).Damage.GetTotal().Float(), Is.EqualTo(30));
                Assert.That(SComp<ProjectileMaxRangeComponent>(spit).Max, Is.EqualTo(10));
            }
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
