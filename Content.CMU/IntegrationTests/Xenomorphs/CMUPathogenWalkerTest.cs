using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.Ghost.Roles.Components;
using Content.Shared._RMC14.Armor;
using Content.Shared._RMC14.Marines.Skills;
using Content.Shared._RMC14.Slow;
using Content.Shared._RMC14.Stamina;
using Content.Shared._RMC14.StatusEffect;
using Content.Shared._RMC14.Stun;
using Content.Shared._RMC14.TacticalMap;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Evolution;
using Content.Shared._RMC14.Xenonids.Fling;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.Parasite;
using Content.Shared._RMC14.Xenonids.Pheromones;
using Content.Shared.CMU;
using Content.Shared.CMU14.Medical.Injuries.Pain;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Mycotoxin;
using Content.Shared.CMU14.Xenomorphs.Pathogen.MycotoxinInject;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Overmind;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Walker;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Prying.Components;
using Content.Shared.StatusEffectNew;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.CMU14.Xenomorphs;

[TestFixture]
public sealed class CMUPathogenWalkerTest : GameTest
{
    [Test]
    public async Task WalkerConversionStripsGearEquipsUnremovableClawsAndBlocksGuns()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var hands = Server.System<SharedHandsSystem>();
            var skills = Server.System<SkillsSystem>();
            var mobState = Server.System<MobStateSystem>();

            var hive = SSpawnAtPosition("CMUPathogenHive", map.GridCoords);
            var harbinger = SSpawnAtPosition("CMU14XenoHarbinger", map.GridCoords);
            Server.System<SharedXenoHiveSystem>().SetHive(harbinger, hive);

            var victim = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(1, 0)));
            var rifle = SSpawnAtPosition("WeaponRifleM4SPR", map.GridCoords.Offset(new Vector2(1, 0)));
            Assert.That(hands.TryPickupAnyHand(victim, rifle), Is.True);

            mobState.ChangeMobState(victim, MobState.Dead);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new CMUMycotoxinInjectDoReanimateEvent(victim, harbinger));

            Assert.That(SEntMan.TryGetComponent<CMUPathogenWalkerComponent>(victim, out var walker), Is.True);
            Assert.That(walker!.MaxRevives, Is.EqualTo(2));
            Assert.That(skills.GetSkill(victim, "RMCSkillFirearms"), Is.EqualTo(0),
                "Walkers should be melee-only and not gain firearms skill");

            var handsComp = SComp<HandsComponent>(victim);
            Assert.That(handsComp.Hands.Count, Is.GreaterThanOrEqualTo(2));
            foreach (var handId in handsComp.Hands.Keys)
            {
                var held = hands.GetHeldItem((victim, handsComp), handId);
                Assert.That(held, Is.Not.Null, $"Expected walker claws in hand {handId}");
                Assert.That(held, Is.Not.EqualTo(rifle), "Rifle must be dropped on conversion");
                Assert.That(SEntMan.HasComponent<CMUPathogenWalkerClawsComponent>(held!.Value), Is.True);
                Assert.That(SEntMan.HasComponent<UnremoveableComponent>(held.Value), Is.True);
                Assert.That(SEntMan.TryGetComponent<PryingComponent>(held.Value, out var clawPry), Is.True);
                Assert.That(clawPry!.PryPowered, Is.True);
                Assert.That(clawPry.Force, Is.False);
                Assert.That(hands.TryDrop((victim, handsComp), handId), Is.False,
                    "Walkers must not be able to drop their claws");
            }

            Assert.That(hands.TryPickupAnyHand(victim, rifle), Is.False,
                "Walkers must not be able to pick up guns once claws occupy their hands");
            Assert.That(SEntMan.TryGetComponent<PryingComponent>(victim, out var walkerPry), Is.True);
            Assert.That(walkerPry!.PryPowered, Is.True);
            Assert.That(walkerPry.Force, Is.False);
        });
    }

    [Test]
    public async Task WalkerCombatResistsStaminaImmunitySpeedNoAliveRegenAndClawEffects()
    {
        var map = await Pair.CreateTestMap();
        EntityUid walkerUid = default;
        FixedPoint2 damageAfterHits = FixedPoint2.Zero;

        await Server.WaitAssertion(() =>
        {
            var hives = Server.System<SharedXenoHiveSystem>();
            var mobState = Server.System<MobStateSystem>();
            var damageable = Server.System<DamageableSystem>();
            var stamina = Server.System<SharedStaminaSystem>();
            var hands = Server.System<SharedHandsSystem>();
            var status = Server.System<StatusEffectsSystem>();

            var hive = SSpawnAtPosition("CMUPathogenHive", map.GridCoords);
            var harbinger = SSpawnAtPosition("CMU14XenoHarbinger", map.GridCoords);
            hives.SetHive(harbinger, hive);

            walkerUid = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(1, 0)));
            var enemy = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(2, 0)));

            mobState.ChangeMobState(walkerUid, MobState.Dead);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new CMUMycotoxinInjectDoReanimateEvent(walkerUid, harbinger));

            Assert.That(SEntMan.HasComponent<PainShockComponent>(walkerUid), Is.False);
            Assert.That(SComp<RMCStunResistanceComponent>(walkerUid).Resistance, Is.EqualTo(10f));

            var speed = SComp<MovementSpeedModifierComponent>(walkerUid);
            Assert.That(speed.SprintSpeedModifier, Is.EqualTo(1.05f).Within(0.01f));
            Assert.That(speed.WalkSpeedModifier, Is.EqualTo(1.05f).Within(0.01f));

            // 0.6x Brute and 0.8x Burn modifiers (CM13 parity)
            var bruteResult = damageable.TryChangeDamage(walkerUid, new DamageSpecifier { DamageDict = { ["Slash"] = 50 } });
            Assert.That(bruteResult, Is.Not.Null);
            Assert.That(bruteResult!.DamageDict["Slash"], Is.EqualTo(FixedPoint2.New(30)));

            var burnResult = damageable.TryChangeDamage(walkerUid, new DamageSpecifier { DamageDict = { ["Heat"] = 50 } });
            Assert.That(burnResult, Is.Not.Null);
            Assert.That(burnResult!.DamageDict["Heat"], Is.EqualTo(FixedPoint2.New(40)));

            damageAfterHits = damageable.GetTotalDamage(walkerUid);

            // Stamina immunity (both RMCStamina removed and SS14 StaminaDamage blocked)
            Assert.That(SEntMan.HasComponent<RMCStaminaComponent>(walkerUid), Is.False);
            var ss14Stamina = SEntMan.EnsureComponent<StaminaComponent>(walkerUid);
            stamina.TakeStaminaDamage(walkerUid, 80f, ss14Stamina);
            Assert.That(ss14Stamina.StaminaDamage, Is.EqualTo(0f));

            // Walker claws apply Daze + Slow on enemies and refuse to harm Pathogen allies
            var claws = hands.GetActiveItem(walkerUid)!.Value;
            var enemyHit = new MeleeHitEvent([enemy], walkerUid, claws, new DamageSpecifier { DamageDict = { ["Slash"] = 25, ["Piercing"] = 10 } }, null);
            SEntMan.EventBus.RaiseLocalEvent(claws, enemyHit);
            Assert.That(enemyHit.Handled, Is.False);
            Assert.That(SEntMan.HasComponent<RMCSlowdownComponent>(enemy), Is.True);
            Assert.That(status.HasStatusEffect(enemy, RMCDazedSystem.StatusEffectDazed), Is.True);

            var allyHit = new MeleeHitEvent([harbinger], walkerUid, claws, new DamageSpecifier { DamageDict = { ["Slash"] = 25, ["Piercing"] = 10 } }, null);
            SEntMan.EventBus.RaiseLocalEvent(claws, allyHit);
            Assert.That(allyHit.Handled, Is.True);
        });

        await Pair.RunSeconds(2);

        await Server.WaitAssertion(() =>
        {
            var damageable = Server.System<DamageableSystem>();
            Assert.That(damageable.GetTotalDamage(walkerUid), Is.EqualTo(damageAfterHits),
                "Walkers should not passively regenerate HP while alive");
        });
    }

    [Test]
    public async Task WalkerAllowsTwoRevivesAndRejectsCorpsesDeadTenMinutes()
    {
        var map = await Pair.CreateTestMap();
        EntityUid walkerUid = default;

        await Server.WaitAssertion(() =>
        {
            var hives = Server.System<SharedXenoHiveSystem>();
            var mobState = Server.System<MobStateSystem>();
            var timing = Server.ResolveDependency<IGameTiming>();

            var hive = SSpawnAtPosition("CMUPathogenHive", map.GridCoords);
            var harbinger = SSpawnAtPosition("CMU14XenoHarbinger", map.GridCoords);
            hives.SetHive(harbinger, hive);

            var freshCorpse = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(1, 0)));
            var nineMinCorpse = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(1, 0)));
            var tenMinCorpse = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(1, 0)));

            mobState.ChangeMobState(freshCorpse, MobState.Dead);
            mobState.ChangeMobState(nineMinCorpse, MobState.Dead);
            mobState.ChangeMobState(tenMinCorpse, MobState.Dead);

            SComp<CMUWalkerCorpseAgeComponent>(nineMinCorpse).DeadSince = timing.CurTime - TimeSpan.FromMinutes(9);
            SComp<CMUWalkerCorpseAgeComponent>(tenMinCorpse).DeadSince = timing.CurTime - TimeSpan.FromMinutes(10);

            bool TryInject(EntityUid target)
            {
                var ev = new CMUXenoMycotoxinInjectActionEvent { Target = target };
                SEntMan.EventBus.RaiseLocalEvent(harbinger, ev);
                return ev.Handled;
            }

            Assert.That(TryInject(tenMinCorpse), Is.False,
                "Corpses dead for 10+ minutes must be too degraded to reanimate");
            Assert.That(TryInject(nineMinCorpse), Is.True,
                "Corpses dead for 9 minutes should still be eligible");

            // Also verify direct reanimate event rejects 10-minute-old corpses
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new CMUMycotoxinInjectDoReanimateEvent(tenMinCorpse, harbinger));
            Assert.That(SEntMan.HasComponent<CMUPathogenWalkerComponent>(tenMinCorpse), Is.False);

            // Reanimate freshCorpse for the 2-revive lifecycle check
            walkerUid = freshCorpse;
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new CMUMycotoxinInjectDoReanimateEvent(walkerUid, harbinger));
            var walker = SComp<CMUPathogenWalkerComponent>(walkerUid);
            Assert.That(walker.MaxRevives, Is.EqualTo(2));
            Assert.That(walker.RevivesUsed, Is.EqualTo(0));

            // Death 1 -> schedules revive #1
            mobState.ChangeMobState(walkerUid, MobState.Dead);
            Assert.That(walker.RevivesUsed, Is.EqualTo(1));
            Assert.That(walker.ReviveAt, Is.Not.Null);
            walker.ReviveAt = timing.CurTime;
        });

        await Server.WaitRunTicks(3);

        await Server.WaitAssertion(() =>
        {
            var mobState = Server.System<MobStateSystem>();
            var timing = Server.ResolveDependency<IGameTiming>();
            var walker = SComp<CMUPathogenWalkerComponent>(walkerUid);

            Assert.That(mobState.IsAlive(walkerUid), Is.True, "Walker should rise after 1st death");

            // Death 2 -> schedules revive #2
            mobState.ChangeMobState(walkerUid, MobState.Dead);
            Assert.That(walker.RevivesUsed, Is.EqualTo(2));
            Assert.That(walker.ReviveAt, Is.Not.Null);
            walker.ReviveAt = timing.CurTime;
        });

        await Server.WaitRunTicks(3);

        await Server.WaitAssertion(() =>
        {
            var mobState = Server.System<MobStateSystem>();
            var walker = SComp<CMUPathogenWalkerComponent>(walkerUid);

            Assert.That(mobState.IsAlive(walkerUid), Is.True, "Walker should rise after 2nd death");

            // Death 3 -> permanent death, no revive scheduled, ghost takeover cleared
            mobState.ChangeMobState(walkerUid, MobState.Dead);
            Assert.That(walker.RevivesUsed, Is.EqualTo(2));
            Assert.That(walker.ReviveAt, Is.Null, "Walker must stay permanently dead after using both revives");
            Assert.That(SEntMan.HasComponent<GhostTakeoverAvailableComponent>(walkerUid), Is.False);
        });
    }

    [Test]
    public async Task OvermindMycotoxinRequiresStrengthenedAndPhysicalForm()
    {
        var map = await Pair.CreateTestMap();
        EntityUid overmindUid = default;
        EntityUid corpseUid = default;

        await Server.WaitAssertion(() =>
        {
            var hives = Server.System<SharedXenoHiveSystem>();
            var mobState = Server.System<MobStateSystem>();
            var timing = Server.ResolveDependency<IGameTiming>();

            var hive = SSpawnAtPosition("CMUPathogenHive", map.GridCoords);
            var core = SSpawnAtPosition("CMU14PathogenBlightCore", map.GridCoords);
            hives.SetHive(core, hive);

            overmindUid = SSpawnAtPosition("CMU14XenoOvermind", map.GridCoords);
            hives.SetHive(overmindUid, hive);

            var overmind = SComp<CMUXenoOvermindComponent>(overmindUid);
            overmind.LinkedCore = core;
            overmind.StrengthenAt = timing.CurTime + TimeSpan.FromMinutes(10);

            corpseUid = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(1, 0)));
            mobState.ChangeMobState(corpseUid, MobState.Dead);
        });

        await Server.WaitRunTicks(3);

        await Server.WaitAssertion(() =>
        {
            var overmind = SComp<CMUXenoOvermindComponent>(overmindUid);
            var appearance = SComp<CMUXenoOvermindAppearanceComponent>(overmindUid);
            Assert.That(overmind.Strengthened, Is.False);
            Assert.That(overmind.PhysicalFormActionEntities.ContainsKey("CMU14ActionXenoPathogenMycotoxinInjectMatriarch"), Is.False);

            // Switch to physical form while still unstrengthened
            appearance.Incorporeal = false;
            var toPhysical = new CMUXenoOvermindFormChangedEvent(false);
            SEntMan.EventBus.RaiseLocalEvent(overmindUid, ref toPhysical);
            Assert.That(overmind.PhysicalFormActionEntities.ContainsKey("CMU14ActionXenoPathogenMycotoxinInjectOvermind"), Is.False,
                "Unstrengthened Overmind must not receive Mycotoxin Injection in physical form");

            var blockedEv = new CMUXenoMycotoxinInjectActionEvent { Target = corpseUid };
            SEntMan.EventBus.RaiseLocalEvent(overmindUid, blockedEv);
            Assert.That(blockedEv.Handled, Is.False,
                "Unstrengthened Overmind must not be able to inject mycotoxin");

            // Trigger 10-minute Strengthened unlock while in physical form
            overmind.StrengthenAt = Server.ResolveDependency<IGameTiming>().CurTime;
        });

        await Server.WaitRunTicks(3);

        await Server.WaitAssertion(() =>
        {
            var overmind = SComp<CMUXenoOvermindComponent>(overmindUid);
            Assert.That(overmind.Strengthened, Is.True);
            Assert.That(SEntMan.HasComponent<CMUXenoMycotoxinInjectComponent>(overmindUid), Is.False,
                "Overmind must not have Mycotoxin Injection (Harbinger is the dedicated Walker creator)");
            Assert.That(overmind.PhysicalFormActionEntities.ContainsKey("CMU14ActionXenoPathogenMycotoxinInjectOvermind"), Is.False,
                "Strengthened Overmind must not unlock Mycotoxin Injection");

            var blockedEv2 = new CMUXenoMycotoxinInjectActionEvent { Target = corpseUid };
            SEntMan.EventBus.RaiseLocalEvent(overmindUid, blockedEv2);
            Assert.That(blockedEv2.Handled, Is.False,
                "Overmind must not be able to inject mycotoxin even when Strengthened in physical form");
        });
    }

    [Test]
    public async Task HarbingerCannotReviveBurstedCorpsesAndPhaseTwoBalance()
    {
        var map = await Pair.CreateTestMap();
        EntityUid popperUid = default;

        await Server.WaitAssertion(() =>
        {
            var hives = Server.System<SharedXenoHiveSystem>();
            var mobState = Server.System<MobStateSystem>();

            var hive = SSpawnAtPosition("CMUPathogenHive", map.GridCoords);
            var harbinger = SSpawnAtPosition("CMU14XenoHarbinger", map.GridCoords);
            hives.SetHive(harbinger, hive);

            // A xeno-bursted or map-bursted corpse (VictimBurstComponent without CMUBloodburstedHostComponent)
            var burstedCorpse = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(1, 0)));
            mobState.ChangeMobState(burstedCorpse, MobState.Dead);
            SEntMan.EnsureComponent<VictimBurstComponent>(burstedCorpse);

            var injectEv = new CMUXenoMycotoxinInjectActionEvent { Target = burstedCorpse };
            SEntMan.EventBus.RaiseLocalEvent(harbinger, injectEv);
            Assert.That(injectEv.Handled, Is.False,
                "Harbingers must not be able to revive bursted corpses");

            SEntMan.EventBus.RaiseEvent(EventSource.Local, new CMUMycotoxinInjectDoReanimateEvent(burstedCorpse, harbinger));
            Assert.That(SEntMan.HasComponent<CMUPathogenWalkerComponent>(burstedCorpse), Is.False,
                "Direct reanimate handler must reject bursted corpses");

            // Phase 2 & middle-ground glass-cannon caste balance assertions
            var venator = SSpawnAtPosition("CMU14XenoVenator", map.GridCoords);
            var bloodletter = SSpawnAtPosition("CMU14XenoVenatorBloodletter", map.GridCoords);
            var brute = SSpawnAtPosition("CMU14XenoBrute", map.GridCoords);
            var sprinter = SSpawnAtPosition("CMU14XenoSprinter", map.GridCoords);
            var root = SSpawnAtPosition("CMU14XenoRoot", map.GridCoords);
            var conditor = SSpawnAtPosition("CMU14XenoConditor", map.GridCoords);
            var blight = SSpawnAtPosition("CMU14XenoBlight", map.GridCoords);
            var neophyte = SSpawnAtPosition("CMU14XenoNeophyte", map.GridCoords);
            var hazeHealer = SSpawnAtPosition("CMU14XenoHazeHealer", map.GridCoords);

            var venatorFling = SComp<XenoFlingComponent>(venator);
            Assert.That(venatorFling.ParalyzeTime, Is.EqualTo(TimeSpan.FromSeconds(1)));
            Assert.That(venatorFling.SlowTime, Is.EqualTo(TimeSpan.FromSeconds(2)));
            Assert.That(SComp<MobThresholdsComponent>(venator).Thresholds[FixedPoint2.New(550)], Is.EqualTo(MobState.Critical));
            Assert.That(SComp<CMArmorComponent>(venator).XenoArmor, Is.EqualTo(25));

            var blThresholds = SComp<MobThresholdsComponent>(bloodletter);
            Assert.That(blThresholds.Thresholds[FixedPoint2.New(500)], Is.EqualTo(MobState.Critical));
            Assert.That(blThresholds.Thresholds[FixedPoint2.New(600)], Is.EqualTo(MobState.Dead));
            Assert.That(SComp<MovementSpeedModifierComponent>(bloodletter).BaseSprintSpeed, Is.EqualTo(6.25f));
            Assert.That(SComp<CMArmorComponent>(bloodletter).XenoArmor, Is.EqualTo(20));

            Assert.That(SComp<MobThresholdsComponent>(harbinger).Thresholds[FixedPoint2.New(575)], Is.EqualTo(MobState.Critical));
            Assert.That(SComp<CMArmorComponent>(harbinger).XenoArmor, Is.EqualTo(20));
            Assert.That(SComp<XenoRegenComponent>(harbinger).HealOffWeeds, Is.False);

            Assert.That(SComp<MobThresholdsComponent>(conditor).Thresholds[FixedPoint2.New(475)], Is.EqualTo(MobState.Critical));
            Assert.That(SComp<CMArmorComponent>(conditor).XenoArmor, Is.EqualTo(15));
            Assert.That(SComp<XenoRegenComponent>(conditor).HealOffWeeds, Is.False);

            Assert.That(SComp<MobThresholdsComponent>(brute).Thresholds[FixedPoint2.New(700)], Is.EqualTo(MobState.Critical));
            Assert.That(SComp<CMArmorComponent>(brute).XenoArmor, Is.EqualTo(30));
            Assert.That(SComp<XenoRegenComponent>(brute).HealOffWeeds, Is.False);
            Assert.That(SComp<MovementSpeedModifierComponent>(brute).BaseSprintSpeed, Is.EqualTo(4.5f));
            Assert.That(SComp<MeleeWeaponComponent>(brute).AttackRate, Is.EqualTo(0.9f).Within(0.01f));

            Assert.That(SComp<MobThresholdsComponent>(blight).Thresholds[FixedPoint2.New(380)], Is.EqualTo(MobState.Critical));
            Assert.That(SComp<CMArmorComponent>(blight).XenoArmor, Is.EqualTo(10));
            Assert.That(SComp<MobThresholdsComponent>(neophyte).Thresholds[FixedPoint2.New(325)], Is.EqualTo(MobState.Critical));
            Assert.That(SComp<MobThresholdsComponent>(hazeHealer).Thresholds[FixedPoint2.New(350)], Is.EqualTo(MobState.Critical));

            var overmind = SSpawnAtPosition("CMU14XenoOvermind", map.GridCoords);
            Assert.That(SComp<XenoEvolutionGranterComponent>(overmind).AnnounceMessage.Id, Is.EqualTo("cmu-new-overmind"));

            var evasion = SComp<DamageEvasionComponent>(sprinter);
            Assert.That(evasion.DamageThreshold, Is.EqualTo(FixedPoint2.New(140)));
            Assert.That(evasion.EvasionBonus, Is.EqualTo(FixedPoint2.New(45)));
            Assert.That(evasion.EvasionDuration, Is.EqualTo(TimeSpan.FromSeconds(2.5)));

            Assert.That(SComp<CMArmorComponent>(root).XenoArmor, Is.EqualTo(25));
            Assert.That(SComp<TacticalMapIconComponent>(root).Icon?.RsiState, Is.EqualTo("root"));

            // Popper spawns a death spore cloud AND gibs cleanly instead of leaving a corpse
            popperUid = SSpawnAtPosition("CMU14XenoPopper", map.GridCoords.Offset(new Vector2(2, 0)));
            hives.SetHive(popperUid, hive);
            mobState.ChangeMobState(popperUid, MobState.Dead);
        });

        await Server.WaitRunTicks(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(popperUid), Is.True,
                "Popper should gib cleanly on death instead of leaving a corpse");
            Assert.That(SEntMan.Count<MycotoxinInjectorComponent>(), Is.GreaterThanOrEqualTo(1),
                "Popper must still spawn its spore cloud before gibbing on death");
        });
    }

    [Test]
    public async Task WalkersReceiveHalfStrengthFriendlyPheromones()
    {
        var map = await Pair.CreateTestMap();
        EntityUid hive = default;
        EntityUid emitter = default;
        EntityUid walkerUid = default;
        float baseSprint = 0f;

        await Server.WaitAssertion(() =>
        {
            var hives = Server.System<SharedXenoHiveSystem>();
            var mobState = Server.System<MobStateSystem>();

            hive = SSpawnAtPosition("CMUPathogenHive", map.GridCoords);
            emitter = SSpawnAtPosition("CMU14XenoHaze", map.GridCoords);
            hives.SetHive(emitter, hive);

            var harbinger = SSpawnAtPosition("CMU14XenoHarbinger", map.GridCoords);
            hives.SetHive(harbinger, hive);

            walkerUid = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(1, 0)));
            mobState.ChangeMobState(walkerUid, MobState.Dead);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new CMUMycotoxinInjectDoReanimateEvent(walkerUid, harbinger));

            baseSprint = SComp<MovementSpeedModifierComponent>(walkerUid).SprintSpeedModifier;

            // Activate Frenzy on friendly Haze (multiplier 2 -> 1.0 effective on Walker)
            Server.System<SharedXenoPheromonesSystem>().SetActivePheromones(emitter, XenoPheromones.Frenzy);
        });

        await Pair.RunSeconds(1.5f);

        await Server.WaitAssertion(() =>
        {
            var walker = SComp<CMUPathogenWalkerComponent>(walkerUid);
            Assert.That(walker.FrenzyMultiplier, Is.GreaterThan(0f));
            Assert.That(SComp<MovementSpeedModifierComponent>(walkerUid).SprintSpeedModifier, Is.GreaterThan(baseSprint));

            // Switch to Warding and confirm damage reduction runs cleanly without exceptions
            Server.System<SharedXenoPheromonesSystem>().SetActivePheromones(emitter, XenoPheromones.Warding);
        });

        await Pair.RunSeconds(1.5f);

        float damagedAfterWarding = 0f;
        await Server.WaitAssertion(() =>
        {
            var walker = SComp<CMUPathogenWalkerComponent>(walkerUid);
            Assert.That(walker.WardingMultiplier, Is.GreaterThan(0f));
            Assert.That(walker.FrenzyMultiplier, Is.EqualTo(0f));

            Server.System<DamageableSystem>().TryChangeDamage(walkerUid, new DamageSpecifier { DamageDict = { ["Blunt"] = 50 } }, false);
            damagedAfterWarding = Server.System<DamageableSystem>().GetTotalDamage(walkerUid).Float();
            // 50 * 0.6 brute = 30, then reduced further by warding
            Assert.That(damagedAfterWarding, Is.LessThan(30f));

            // Switch to Recovery and confirm light healing
            Server.System<SharedXenoPheromonesSystem>().SetActivePheromones(emitter, XenoPheromones.Recovery);
        });

        await Pair.RunSeconds(2.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<CMUPathogenWalkerComponent>(walkerUid).RecoveryMultiplier, Is.GreaterThan(0f));
            Assert.That(Server.System<DamageableSystem>().GetTotalDamage(walkerUid).Float(), Is.LessThan(damagedAfterWarding));
        });
    }

    [Test]
    public async Task WalkerHiveCapLimitsConcurrentWalkersToFiveAndFreesOnPermanentDeath()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var hives = Server.System<SharedXenoHiveSystem>();
            var mobState = Server.System<MobStateSystem>();

            var hive = SSpawnAtPosition("CMUPathogenHive", map.GridCoords);
            var harbinger = SSpawnAtPosition("CMU14XenoHarbinger", map.GridCoords);
            hives.SetHive(harbinger, hive);

            var victims = new List<EntityUid>();
            for (var i = 0; i < 6; i++)
            {
                var victim = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(1, 0)));
                mobState.ChangeMobState(victim, MobState.Dead);
                victims.Add(victim);
            }

            // First 5 Walkers succeed
            for (var i = 0; i < 5; i++)
            {
                SEntMan.EventBus.RaiseEvent(EventSource.Local, new CMUMycotoxinInjectDoReanimateEvent(victims[i], harbinger));
                Assert.That(SEntMan.HasComponent<CMUPathogenWalkerComponent>(victims[i]), Is.True,
                    $"Walker #{i + 1} should be created within the 5-Walker cap");
            }

            // 6th is blocked by the 5-Walker cap
            var capEv = new CMUWalkerCapacityEvent(harbinger);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref capEv);
            Assert.That(capEv.Full, Is.True, "Hive should report full at 5 concurrent Walkers");

            SEntMan.EventBus.RaiseEvent(EventSource.Local, new CMUMycotoxinInjectDoReanimateEvent(victims[5], harbinger));
            Assert.That(SEntMan.HasComponent<CMUPathogenWalkerComponent>(victims[5]), Is.False,
                "6th Walker must be rejected when hive is at the 5-Walker cap");

            // Permanently kill Walker #1 (exhaust both revives) -> frees a slot
            var firstWalker = SComp<CMUPathogenWalkerComponent>(victims[0]);
            firstWalker.RevivesUsed = firstWalker.MaxRevives;
            mobState.ChangeMobState(victims[0], MobState.Dead);
            Assert.That(firstWalker.ReviveAt, Is.Null);

            var capAfterDeath = new CMUWalkerCapacityEvent(harbinger);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref capAfterDeath);
            Assert.That(capAfterDeath.Full, Is.False, "Permanent death of a Walker must free a hive slot");

            SEntMan.EventBus.RaiseEvent(EventSource.Local, new CMUMycotoxinInjectDoReanimateEvent(victims[5], harbinger));
            Assert.That(SEntMan.HasComponent<CMUPathogenWalkerComponent>(victims[5]), Is.True,
                "6th Walker should succeed once a slot is freed");
        });
    }
}
