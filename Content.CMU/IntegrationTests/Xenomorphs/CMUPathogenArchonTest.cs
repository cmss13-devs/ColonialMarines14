using System.Reflection;
using Content.IntegrationTests.Fixtures;
using Content.Server.Atmos.EntitySystems;
using Content.Server.CMU14.Xenomorphs.Pathogen.Overmind;
using Content.Server.GameTicking;
using Content.Shared.Atmos.Components;
using Content.Shared.CMU14.Xenomorphs.Pathogen.FogPillar;
using Content.Shared.GameTicking;
using Content.Shared._RMC14.Armor;
using Content.Shared._RMC14.Atmos;
using Content.Shared._RMC14.Shields;
using Content.Shared._RMC14.TacticalMap;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Collision;
using Content.Shared._RMC14.Xenonids.Evolution;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.HiveLeader;
using Content.Shared._RMC14.Xenonids.Lifesteal;
using Content.Shared._RMC14.Xenonids.ManageHive;
using Content.Shared._RMC14.Xenonids.ManageHive.Boons;
using Content.Shared._RMC14.Xenonids.Maturing;
using Content.Shared._RMC14.Xenonids.Pheromones;
using Content.Shared._RMC14.Xenonids.Plasma;
using Content.Shared._RMC14.Xenonids.ScissorCut;
using Content.Shared.ActionBlocker;
using Content.Shared.CMU14.Threats;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Archon;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Cyclone;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Haze;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Neophyte;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Overmind;
using Content.Shared._RMC14.BlurredVision;
using Content.Shared._RMC14.Slow;
using Content.Shared._RMC14.Xenonids.Construction;
using Content.Shared._RMC14.Xenonids.Construction.Events;
using Content.Shared._RMC14.Xenonids.Parasite;
using Content.Shared._RMC14.Xenonids.Projectile.Spit.Slowing;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Mycotoxin;
using Content.Shared.Movement.Components;
using Content.Shared.Standing;
using Content.Shared.CMU14.Yautja;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.CMU14.Xenomorphs;

[TestFixture]
public sealed class CMUPathogenArchonTest : GameTest
{
    [Test]
    public async Task ArchonReplacesPathogenThreatLeaderAndMatchesParityStats()
    {
        var map = await Pair.CreateTestMap();
        EntityUid archon = default;
        await Server.WaitAssertion(() =>
        {
            var distress = SProtoMan.Index<PartySpawnPrototype>("NeomorphsThreatSpawns");
            Assert.That(distress.LeadersToSpawn.GetValueOrDefault("CMU14XenoArchon"), Is.EqualTo(1));
            Assert.That(distress.LeadersToSpawn.ContainsKey("CMU14XenoOvermind"), Is.False);

            var cf = SProtoMan.Index<PartySpawnPrototype>("NeomorphsThreatSpawnsCF");
            Assert.That(cf.LeadersToSpawn.GetValueOrDefault("CMU14XenoArchon"), Is.EqualTo(1));
            Assert.That(cf.LeadersToSpawn.ContainsKey("CMU14XenoOvermind"), Is.False);

            // Roundstart Archon spawns immature (500/600 HP, no Cyclone/Savage/Lifesteal) to prevent survivor rush.
            archon = SSpawnAtPosition("CMU14XenoArchon", map.GridCoords);
            var thresholds = SEntMan.GetComponent<MobThresholdsComponent>(archon);
            Assert.That(thresholds.Thresholds[500], Is.EqualTo(MobState.Critical));
            Assert.That(thresholds.Thresholds[600], Is.EqualTo(MobState.Dead));
            Assert.That(SEntMan.HasComponent<XenoMaturingComponent>(archon), Is.True);
            Assert.That(SEntMan.HasComponent<CMUXenoCycloneComponent>(archon), Is.False);
            Assert.That(SEntMan.HasComponent<XenoScissorCutComponent>(archon), Is.False);
            Assert.That(SEntMan.HasComponent<XenoLifestealComponent>(archon), Is.False);

            var armor = SEntMan.GetComponent<CMArmorComponent>(archon);
            Assert.That(armor.XenoArmor, Is.EqualTo(25));
            Assert.That(armor.ExplosionArmor, Is.EqualTo(100));

            var plasma = SEntMan.GetComponent<XenoPlasmaComponent>(archon);
            Assert.That(plasma.MaxPlasma, Is.EqualTo(1000));
            Assert.That(plasma.PlasmaRegenOnWeeds, Is.EqualTo(FixedPoint2.New(4.5)));

            var phero = SEntMan.GetComponent<XenoPheromonesComponent>(archon);
            Assert.That(phero.PheromonesMultiplier, Is.EqualTo(FixedPoint2.New(5)));

            var step = SEntMan.GetComponent<StunFriendlyXenoOnStepComponent>(archon);
            Assert.That(step.Duration, Is.EqualTo(TimeSpan.FromSeconds(0.5)));
            Assert.That(step.Whitelist?.Components, Does.Contain("CMUXenoOvermind"));

            Assert.That(SEntMan.GetComponent<TacticalMapUserComponent>(archon).CanDraw, Is.True);
            Assert.That(SEntMan.HasComponent<ExcludedFromKingVoteComponent>(archon), Is.True);
            Assert.That(SEntMan.HasComponent<ManageHiveComponent>(archon), Is.True);
            Assert.That(SEntMan.HasComponent<HiveLeaderGranterComponent>(archon), Is.True);

            // Mature Archon unlocks full 1000/1100 HP, Lifesteal, Cyclone, and Savage.
            var maturing = SEntMan.GetComponent<XenoMaturingComponent>(archon);
            Assert.That(maturing.Delay, Is.EqualTo(TimeSpan.FromMinutes(10)));
            SEntMan.System<XenoMaturingSystem>().Mature((archon, maturing));
        });

        await Server.WaitRunTicks(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<XenoMaturingComponent>(archon), Is.False);
            var thresholds = SEntMan.GetComponent<MobThresholdsComponent>(archon);
            Assert.That(thresholds.Thresholds[1000], Is.EqualTo(MobState.Critical));
            Assert.That(thresholds.Thresholds[1100], Is.EqualTo(MobState.Dead));

            var lifesteal = SEntMan.GetComponent<XenoLifestealComponent>(archon);
            Assert.That(lifesteal.BasePercentage, Is.EqualTo(FixedPoint2.New(0.02)));
            Assert.That(lifesteal.MaxPercentage, Is.EqualTo(FixedPoint2.New(0.05)));
            Assert.That(lifesteal.MinHeal, Is.EqualTo(FixedPoint2.New(20)));
            Assert.That(lifesteal.MaxHeal, Is.EqualTo(FixedPoint2.New(40)));

            var cyclone = SEntMan.GetComponent<CMUXenoCycloneComponent>(archon);
            Assert.That(cyclone.PlasmaCost, Is.EqualTo(0f));
            Assert.That(cyclone.ActivationDelay, Is.EqualTo(TimeSpan.FromSeconds(1)));
            Assert.That(cyclone.BaseDamage, Is.EqualTo(35f));
            Assert.That(cyclone.CycleDamage, Is.EqualTo(25f));
            Assert.That(cyclone.ArmorPenetration, Is.EqualTo(20));
            Assert.That(cyclone.DamageType.Id, Is.EqualTo("Piercing"));
            Assert.That(cyclone.ExtraCycles, Is.EqualTo(4));
            Assert.That(cyclone.CycleShieldValue, Is.EqualTo(65f));
            Assert.That(cyclone.CycleShieldDuration, Is.EqualTo(TimeSpan.FromSeconds(3)));

            var savage = SEntMan.GetComponent<XenoScissorCutComponent>(archon);
            Assert.That(savage.Damage.GetTotal(), Is.EqualTo(FixedPoint2.New(50)));
            Assert.That(savage.SuperSlowDuration, Is.EqualTo(TimeSpan.FromSeconds(4.5)));
            Assert.That(savage.AlwaysSlows, Is.False);
        });
    }

    [Test]
    public async Task ArchonKillScalingYautjaMultiplierAndSavageUnlock()
    {
        var map = await Pair.CreateTestMap();
        EntityUid hive = default;
        EntityUid archon = default;
        EntityUid marine = default;
        EntityUid yautja = default;

        await Server.WaitAssertion(() =>
        {
            hive = SSpawnAtPosition("CMUPathogenHive", map.GridCoords);
            archon = SSpawnAtPosition("CMU14XenoArchon", map.GridCoords);
            marine = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            yautja = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            SEntMan.EnsureComponent<YautjaComponent>(yautja);

            var hives = SEntMan.System<SharedXenoHiveSystem>();
            var mobState = SEntMan.System<MobStateSystem>();
            hives.SetHive(archon, hive);

            // Immature Archon does not farm kill stacks on early survivors.
            var earlyVictim = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            mobState.ChangeMobState(earlyVictim, MobState.Dead, origin: archon);
            Assert.That(SEntMan.GetComponent<CMUXenoArchonComponent>(archon).Kills, Is.EqualTo(0));

            SEntMan.System<XenoMaturingSystem>().Mature((archon, SEntMan.GetComponent<XenoMaturingComponent>(archon)));
        });

        await Server.WaitRunTicks(2);

        await Server.WaitAssertion(() =>
        {
            var mobState = SEntMan.System<MobStateSystem>();
            var baseDamage = SEntMan.GetComponent<MeleeWeaponComponent>(archon).Damage;
            Assert.That(baseDamage.GetTotal(), Is.EqualTo(FixedPoint2.New(40)));

            // 0 kills: normal marine gets 0 bonus; Yautja gets 1.5x (+20 bonus).
            var hitMarine0 = new MeleeHitEvent(new List<EntityUid> { marine }, archon, archon, baseDamage, null);
            SEntMan.EventBus.RaiseLocalEvent(archon, hitMarine0);
            Assert.That(hitMarine0.BonusDamage.GetTotal(), Is.EqualTo(FixedPoint2.Zero));

            var hitYautja0 = new MeleeHitEvent(new List<EntityUid> { yautja }, archon, archon, baseDamage, null);
            SEntMan.EventBus.RaiseLocalEvent(archon, hitYautja0);
            Assert.That(hitYautja0.BonusDamage.GetTotal(), Is.EqualTo(FixedPoint2.New(20)));

            // Kill 10 hostiles -> unlocks Savage superslow and grants +10 flat melee damage.
            for (var i = 0; i < 10; i++)
            {
                var victim = SSpawnAtPosition("CMMobHuman", map.GridCoords);
                mobState.ChangeMobState(victim, MobState.Dead, origin: archon);
            }

            var archonComp = SEntMan.GetComponent<CMUXenoArchonComponent>(archon);
            Assert.That(archonComp.Kills, Is.EqualTo(10));
            Assert.That(SEntMan.GetComponent<XenoScissorCutComponent>(archon).AlwaysSlows, Is.True);

            var hitMarine10 = new MeleeHitEvent(new List<EntityUid> { marine }, archon, archon, baseDamage, null);
            SEntMan.EventBus.RaiseLocalEvent(archon, hitMarine10);
            Assert.That(hitMarine10.BonusDamage.GetTotal(), Is.EqualTo(FixedPoint2.New(10)));

            // Yautja 1.5x applies before +kills -> 40*0.5 + 10 = +30 bonus (70 total).
            var hitYautja10 = new MeleeHitEvent(new List<EntityUid> { yautja }, archon, archon, baseDamage, null);
            SEntMan.EventBus.RaiseLocalEvent(archon, hitYautja10);
            Assert.That(hitYautja10.BonusDamage.GetTotal(), Is.EqualTo(FixedPoint2.New(30)));

            // Kills cap at 20.
            for (var i = 0; i < 15; i++)
            {
                var victim = SSpawnAtPosition("CMMobHuman", map.GridCoords);
                mobState.ChangeMobState(victim, MobState.Dead, origin: archon);
            }

            Assert.That(archonComp.Kills, Is.EqualTo(20));
        });
    }

    [Test]
    public async Task ArchonEvolutionGatesAndTenMinuteDeathCooldown()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            foreach (var casteId in new[] { "CMU14XenoSprinter", "CMU14XenoHaze", "CMU14XenoNeomorph", "CMU14XenoBlight" })
            {
                var proto = SProtoMan.Index<EntityPrototype>(casteId);
                Assert.That(proto.TryGetComponent<XenoEvolutionComponent>(out var evo, SEntMan.ComponentFactory), Is.True);
                Assert.That(evo!.EvolvesToWithoutPoints, Does.Contain(new EntProtoId("CMU14XenoArchon")), casteId);
            }

            var hive = SSpawnAtPosition("CMUPathogenHive", map.GridCoords);
            var archon = SSpawnAtPosition("CMU14XenoArchon", map.GridCoords);
            var neo = SSpawnAtPosition("CMU14XenoNeomorph", map.GridCoords);
            var hives = SEntMan.System<SharedXenoHiveSystem>();
            var mobState = SEntMan.System<MobStateSystem>();
            var timing = Server.ResolveDependency<IGameTiming>();

            hives.SetHive(archon, hive);
            hives.SetHive(neo, hive);

            // Kill Archon -> starts 8-minute death lockout.
            mobState.ChangeMobState(archon, MobState.Dead);

            var hiveState = SEntMan.GetComponent<CMUPathogenHiveStateComponent>(hive);
            Assert.That(hiveState.LastArchonDeath, Is.Not.Null);
            Assert.That(hiveState.ArchonDeathCooldown, Is.EqualTo(TimeSpan.FromMinutes(8)));

            var blocked = new CMUAttemptXenoEvolveEvent(neo, "CMU14XenoArchon", false);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref blocked);
            Assert.That(blocked.Cancelled, Is.True);

            // Once 8 minutes elapse, evolution into Archon is allowed again.
            hiveState.LastArchonDeath = timing.CurTime - TimeSpan.FromMinutes(9);
            var allowed = new CMUAttemptXenoEvolveEvent(neo, "CMU14XenoArchon", false);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref allowed);
            Assert.That(allowed.Cancelled, Is.False);
        });
    }

    [Test]
    public async Task ArchonCycloneAppliesShieldAndImmobilizesDuringWindup()
    {
        var map = await Pair.CreateTestMap();
        EntityUid archon = default;
        await Server.WaitAssertion(() =>
        {
            archon = SSpawnAtPosition("CMU14XenoArchon", map.GridCoords);
            var minds = SEntMan.System<SharedMindSystem>();
            minds.TransferTo(minds.GetOrCreateMind(Pair.Player!.UserId).Owner, archon);
            SEntMan.System<XenoMaturingSystem>().Mature((archon, SEntMan.GetComponent<XenoMaturingComponent>(archon)));
        });

        await Server.WaitRunTicks(2);

        await Server.WaitAssertion(() =>
        {
            var actionBlocker = SEntMan.System<ActionBlockerSystem>();
            Assert.That(actionBlocker.UpdateCanMove(archon), Is.True);
            var ev = new CMUXenoCycloneActionEvent { Performer = archon };

            SEntMan.EventBus.RaiseLocalEvent(archon, ev);
            Assert.That(ev.Handled, Is.True);
            Assert.That(SEntMan.GetComponent<XenoPlasmaComponent>(archon).Plasma, Is.EqualTo(FixedPoint2.New(1000)));
            Assert.That(SEntMan.HasComponent<CMUXenoCycloneWindupComponent>(archon), Is.True);
            Assert.That(actionBlocker.CanMove(archon), Is.False);

            var shield = SEntMan.GetComponent<XenoShieldComponent>(archon);
            Assert.That(shield.Active, Is.True);
            Assert.That(shield.ShieldAmount, Is.EqualTo(FixedPoint2.New(260)));

            // Completing the windup do-after releases immobilization.
            var doAfterEv = new CMUXenoCycloneDoAfterEvent();
            var doAfterArgs = new DoAfterArgs(SEntMan, archon, TimeSpan.FromSeconds(1), doAfterEv, archon);
            doAfterEv.DoAfter = new DoAfter(0, doAfterArgs, TimeSpan.Zero);
            SEntMan.EventBus.RaiseLocalEvent(archon, doAfterEv);
            Assert.That(doAfterEv.Handled, Is.True);
            Assert.That(SEntMan.HasComponent<CMUXenoCycloneWindupComponent>(archon), Is.False);
            Assert.That(actionBlocker.CanMove(archon), Is.True);
        });

        await Server.WaitRunTicks(2);

        await Server.WaitAssertion(() =>
        {
            var query = SEntMan.EntityQueryEnumerator<CMUXenoArchonComponent>();
            Assert.That(query.MoveNext(out var currentArchon, out _), Is.True);
            Assert.That(SEntMan.HasComponent<CMUXenoCycloneWindupComponent>(currentArchon), Is.False);
            Assert.That(SEntMan.System<ActionBlockerSystem>().CanMove(currentArchon), Is.True);
        });
    }

    [Test]
    public async Task MatriarchIsPathogenKingEquivalent()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var hive = SSpawnAtPosition("CMUPathogenHive", map.GridCoords);
            var hiveComp = SEntMan.GetComponent<HiveComponent>(hive);
            Assert.That(hiveComp.KingPrototype, Is.EqualTo(new EntProtoId("CMU14XenoMatriarch")));

            var matriarch = SSpawnAtPosition("CMU14XenoMatriarch", map.GridCoords);
            var xenoComp = SEntMan.GetComponent<XenoComponent>(matriarch);
            Assert.That(xenoComp.Tier, Is.EqualTo(0));
            Assert.That(xenoComp.BypassTierCount, Is.True);
            Assert.That(xenoComp.CountedInSlots, Is.False);
            Assert.That(xenoComp.CMUWatchWindowKing, Is.True);
            Assert.That(SEntMan.HasComponent<HiveBoonKingComponent>(matriarch), Is.True);

            var core = SSpawnAtPosition("CMU14PathogenBlightCore", map.GridCoords);
            var hives = SEntMan.System<SharedXenoHiveSystem>();
            hives.SetHive(core, hive);

            var boonEv = new HiveBoonActivateKingEvent
            {
                Hive = (hive, hiveComp),
                Core = core,
                Boon = core,
            };
            SEntMan.EventBus.RaiseEvent(EventSource.Local, (object) boonEv);

            var cocoonQuery = SEntMan.EntityQueryEnumerator<HiveKingCocoonComponent>();
            Assert.That(cocoonQuery.MoveNext(out _, out var cocoon), Is.True);
            Assert.That(cocoon!.Spawn, Is.EqualTo(new EntProtoId("CMU14XenoMatriarch")));
        });
    }

    [Test]
    public async Task BlightCoreDirectMergeAndCoexistenceWithArchon()
    {
        var map = await Pair.CreateTestMap();
        EntityUid hive = default;
        EntityUid core = default;
        EntityUid archon = default;
        EntityUid neo = default;

        await Server.WaitAssertion(() =>
        {
            hive = SSpawnAtPosition("CMUPathogenHive", map.GridCoords);
            core = SSpawnAtPosition("CMU14PathogenBlightCore", map.GridCoords);
            archon = SSpawnAtPosition("CMU14XenoArchon", map.GridCoords);
            neo = SSpawnAtPosition("CMU14XenoNeomorph", map.GridCoords);

            var hives = SEntMan.System<SharedXenoHiveSystem>();
            foreach (var ent in new[] { core, archon, neo })
                hives.SetHive(ent, hive);

            var minds = SEntMan.System<SharedMindSystem>();
            minds.TransferTo(minds.GetOrCreateMind(Pair.Player!.UserId).Owner, archon);

            // Mature Archon before merging so we also verify mature state survives Exit Overmind.
            SEntMan.System<XenoMaturingSystem>().Mature((archon, SEntMan.GetComponent<XenoMaturingComponent>(archon)));
        });

        await Server.WaitRunTicks(2);

        await Server.WaitAssertion(() =>
        {
            var hives = SEntMan.System<SharedXenoHiveSystem>();

            // Accumulate 7 kills on Archon so we can verify kill persistence across Overmind exit.
            var archonSys = SEntMan.System<CMUXenoArchonSystem>();
            archonSys.SetKills((archon, SEntMan.GetComponent<CMUXenoArchonComponent>(archon)), 7);

            // Archon is NOT Hive.CurrentQueen, so a non-Archon xeno can stand for Overmind and coexist with Archon.
            var hiveComp = SEntMan.GetComponent<HiveComponent>(hive);
            Assert.That(hives.HasHiveQueen((hive, hiveComp)), Is.False);

            var blightCoreSys = SEntMan.System<CMUBlightCoreSystem>();
            Assert.That(blightCoreSys.CanDirectMergeOvermind(archon, (hive, hiveComp)), Is.True);
            Assert.That(blightCoreSys.CanDirectMergeOvermind(neo, (hive, hiveComp)), Is.False);

            // Non-Archon starts a hive vote while Archon is alive.
            var ui = SEntMan.System<UserInterfaceSystem>();
            SEntMan.EventBus.RaiseLocalEvent(core, new BlightCoreAcceptMessage
            {
                Actor = neo,
                Candidate = SEntMan.GetNetEntity(neo),
            });
            Assert.That(ui.TryGetUiState<BlightCoreVoteBuiState>(neo, BlightCoreUiKey.Vote, out _), Is.True);

            // Archon directly merges via the 5s do-after, cancelling the vote and becoming Overmind.
            var mergeDoAfter = new CMUXenoBlightCoreDirectMergeDoAfterEvent();
            var doAfterArgs = new DoAfterArgs(SEntMan, archon, TimeSpan.FromSeconds(5), mergeDoAfter, core, target: core);
            mergeDoAfter.DoAfter = new DoAfter(0, doAfterArgs, TimeSpan.Zero);
            SEntMan.EventBus.RaiseLocalEvent(core, mergeDoAfter);
            Assert.That(mergeDoAfter.Handled, Is.True);
        });

        await Server.WaitRunTicks(3);

        await Server.WaitAssertion(() =>
        {
            var overmindQuery = SEntMan.EntityQueryEnumerator<CMUXenoOvermindComponent>();
            Assert.That(overmindQuery.MoveNext(out var overmindUid, out var overmindComp), Is.True);
            Assert.That(overmindComp!.LinkedCore, Is.EqualTo(core));
            Assert.That(overmindComp.PreviousCaste, Is.EqualTo(new EntProtoId("CMU14XenoArchon")));

            // Step down via Exit Overmind do-after -> returns as Archon with preserved kills.
            var exitDoAfter = new CMUXenoOvermindExitDoAfterEvent();
            var exitArgs = new DoAfterArgs(SEntMan, overmindUid, TimeSpan.FromSeconds(10), exitDoAfter, overmindUid);
            exitDoAfter.DoAfter = new DoAfter(0, exitArgs, TimeSpan.Zero);
            SEntMan.EventBus.RaiseLocalEvent(overmindUid, exitDoAfter);
            Assert.That(exitDoAfter.Handled, Is.True);
        });

        await Server.WaitRunTicks(3);

        await Server.WaitAssertion(() =>
        {
            var coreComp = SEntMan.GetComponent<CMUBlightCoreComponent>(core);
            Assert.That(coreComp.CurrentOvermind, Is.Null);

            var archonQuery = SEntMan.EntityQueryEnumerator<CMUXenoArchonComponent>();
            Assert.That(archonQuery.MoveNext(out var returnedArchon, out var returnedComp), Is.True);
            Assert.That(returnedArchon, Is.Not.EqualTo(archon));
            Assert.That(returnedComp!.Kills, Is.EqualTo(7));
            Assert.That(SEntMan.HasComponent<XenoMaturingComponent>(returnedArchon), Is.False);
            Assert.That(SEntMan.HasComponent<CMUXenoCycloneComponent>(returnedArchon), Is.True);
        });
    }

    [Test]
    public async Task PathogenHiveUnlocksMatchScheduleAndStayIsolatedFromXenoHive()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var pathoHive = SSpawnAtPosition("CMUPathogenHive", map.GridCoords);
            var xenoHive = SSpawnAtPosition("CMXenoHive", map.GridCoords);

            var pathoUnlocks = SEntMan.GetComponent<HiveComponent>(pathoHive).Unlocks;
            var xenoUnlocks = SEntMan.GetComponent<HiveComponent>(xenoHive).Unlocks;

            Assert.That(pathoUnlocks[TimeSpan.FromMinutes(1)], Does.Contain(new EntProtoId("CMU14XenoNeophyte")));
            Assert.That(pathoUnlocks[TimeSpan.FromMinutes(3)], Does.Contain(new EntProtoId("CMU14XenoHaze")));
            Assert.That(pathoUnlocks[TimeSpan.FromMinutes(4)], Does.Contain(new EntProtoId("CMU14XenoSprinter")));
            Assert.That(pathoUnlocks[TimeSpan.FromMinutes(6)], Does.Contain(new EntProtoId("CMU14XenoNeomorph")));
            Assert.That(pathoUnlocks[TimeSpan.FromMinutes(9)], Does.Contain(new EntProtoId("CMU14XenoBlight")));
            Assert.That(pathoUnlocks[TimeSpan.FromMinutes(9)], Does.Contain(new EntProtoId("CMU14XenoConditor")));
            Assert.That(pathoUnlocks[TimeSpan.FromMinutes(15)], Does.Contain(new EntProtoId("CMU14XenoBrute")));
            Assert.That(pathoUnlocks[TimeSpan.FromMinutes(15)], Does.Contain(new EntProtoId("CMU14XenoHarbinger")));
            Assert.That(pathoUnlocks[TimeSpan.FromMinutes(15)], Does.Contain(new EntProtoId("CMU14XenoRoot")));
            Assert.That(pathoUnlocks[TimeSpan.FromMinutes(15)], Does.Contain(new EntProtoId("CMU14XenoVenator")));

            var allPathoIds = pathoUnlocks.Values.SelectMany(v => v).ToList();
            Assert.That(allPathoIds, Does.Not.Contain(new EntProtoId("CMXenoDrone")));
            Assert.That(allPathoIds, Does.Not.Contain(new EntProtoId("CMXenoCrusher")));

            var allXenoIds = xenoUnlocks.Values.SelectMany(v => v).ToList();
            Assert.That(allXenoIds, Does.Contain(new EntProtoId("CMXenoDrone")));
            Assert.That(allXenoIds, Does.Not.Contain(new EntProtoId("CMU14XenoNeophyte")));
            Assert.That(allXenoIds, Does.Not.Contain(new EntProtoId("CMU14XenoHaze")));
            Assert.That(allXenoIds, Does.Not.Contain(new EntProtoId("CMU14XenoNeomorph")));
            Assert.That(allXenoIds, Does.Not.Contain(new EntProtoId("CMU14XenoConditor")));
        });
    }

    [Test]
    public async Task NeophyteIsPathogenDroneBuilderWithDownedSlashSlowAndDistinctFromHaze()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var hives = Server.System<SharedXenoHiveSystem>();
            var standing = Server.System<StandingStateSystem>();
            var hive = SSpawnAtPosition("CMUPathogenHive", map.GridCoords);

            var burster = SSpawnAtPosition("CMU14XenoBloodburster", map.GridCoords);
            var bursterEvo = SComp<XenoEvolutionComponent>(burster);
            Assert.That(bursterEvo.EvolvesTo, Does.Contain(new EntProtoId("CMU14XenoNeophyte")));
            Assert.That(bursterEvo.EvolvesTo, Does.Contain(new EntProtoId("CMU14XenoHaze")));
            Assert.That(bursterEvo.EvolvesTo, Does.Contain(new EntProtoId("CMU14XenoSprinter")));

            var neophyte = SSpawnAtPosition("CMU14XenoNeophyte", map.GridCoords);
            hives.SetHive(neophyte, hive);
            var neophyteXeno = SComp<XenoComponent>(neophyte);
            var neophyteEvo = SComp<XenoEvolutionComponent>(neophyte);
            var neophyteBuild = SComp<XenoConstructionComponent>(neophyte);

            Assert.That(neophyteXeno.Tier, Is.EqualTo(1));
            Assert.That(neophyteXeno.UnlockAt, Is.EqualTo(TimeSpan.FromMinutes(1)));
            Assert.That(neophyteBuild.CanBuild, Does.Contain(new EntProtoId("CMU14XenoMyceliumWall")));
            Assert.That(neophyteBuild.CanBuild, Does.Contain(new EntProtoId("CMU14XenoMyceliumDoor")));
            Assert.That(neophyteEvo.EvolvesTo, Does.Contain(new EntProtoId("CMU14XenoNeomorph")));
            Assert.That(neophyteEvo.EvolvesToWithoutPoints, Does.Contain(new EntProtoId("CMU14XenoArchon")));

            var haze = SSpawnAtPosition("CMU14XenoHaze", map.GridCoords);
            var hazeXeno = SComp<XenoComponent>(haze);
            var hazeEvo = SComp<XenoEvolutionComponent>(haze);
            var hazeBuild = SComp<XenoConstructionComponent>(haze);

            Assert.That(hazeXeno.Tier, Is.EqualTo(1));
            Assert.That(hazeXeno.UnlockAt, Is.EqualTo(TimeSpan.FromMinutes(3)));
            Assert.That(hazeBuild.CanBuild, Is.Empty, "Resin wall/door building belongs to Neophyte");
            Assert.That(hazeEvo.EvolvesTo, Does.Contain(new EntProtoId("CMU14XenoBlight")));
            Assert.That(hazeEvo.EvolvesTo, Does.Not.Contain(new EntProtoId("CMU14XenoNeomorph")));

            // Downed-target slash slow passive: slows floored enemies only
            var standingHuman = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(1, 0)));
            var downedHuman = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(2, 0)));
            standing.Down(downedHuman, playSound: false, dropHeldItems: false, force: true);

            var baseDmg = new DamageSpecifier { DamageDict = { ["Slash"] = 9 } };
            SEntMan.EventBus.RaiseLocalEvent(neophyte, new MeleeHitEvent([standingHuman], neophyte, neophyte, baseDmg, null));
            Assert.That(SEntMan.HasComponent<RMCSlowdownComponent>(standingHuman), Is.False);

            SEntMan.EventBus.RaiseLocalEvent(neophyte, new MeleeHitEvent([downedHuman], neophyte, neophyte, baseDmg, null));
            Assert.That(SEntMan.HasComponent<RMCSlowdownComponent>(downedHuman), Is.True);
        });
    }

    [Test]
    public async Task HazeReworkHasSlowingSpitAndNonInfectiousBlindingSporeShroud()
    {
        var map = await Pair.CreateTestMap();
        EntityUid haze = default;
        EntityUid marine = default;
        EntityUid friendly = default;

        await Server.WaitAssertion(() =>
        {
            var hives = Server.System<SharedXenoHiveSystem>();
            var hive = SSpawnAtPosition("CMUPathogenHive", map.GridCoords);

            haze = SSpawnAtPosition("CMU14XenoHaze", map.GridCoords);
            hives.SetHive(haze, hive);

            var hazeXeno = SComp<XenoComponent>(haze);
            Assert.That(SEntMan.HasComponent<XenoSlowingSpitComponent>(haze), Is.True);
            Assert.That(SEntMan.HasComponent<CMUXenoSporeShroudComponent>(haze), Is.True);
            Assert.That(hazeXeno.ActionIds, Does.Contain(new EntProtoId("CMU14ActionXenoPathogenSlowingSpit")));
            Assert.That(hazeXeno.ActionIds, Does.Contain(new EntProtoId("CMU14ActionXenoPathogenSporeShroud")));
            Assert.That(hazeXeno.ActionIds, Does.Contain(new EntProtoId("CMU14ActionXenoPathogenDirectSporeInfect")));
            Assert.That(SComp<MovementSpeedModifierComponent>(haze).BaseSprintSpeed, Is.EqualTo(5.75f).Within(0.01f));

            // Out-of-range target rejected without spending plasma
            var plasmaBefore = SComp<XenoPlasmaComponent>(haze).Plasma;
            var farEv = new CMUXenoSporeShroudActionEvent { Target = map.GridCoords.Offset(new Vector2(10, 0)) };
            SEntMan.EventBus.RaiseLocalEvent(haze, farEv);
            Assert.That(farEv.Handled, Is.False);
            Assert.That(SComp<XenoPlasmaComponent>(haze).Plasma, Is.EqualTo(plasmaBefore));

            var targetPos = map.GridCoords.Offset(new Vector2(2, 0));
            marine = SSpawnAtPosition("CMMobHuman", targetPos);
            friendly = SSpawnAtPosition("CMU14XenoNeophyte", targetPos);
            hives.SetHive(friendly, hive);

            var shroudEv = new CMUXenoSporeShroudActionEvent { Target = targetPos };
            SEntMan.EventBus.RaiseLocalEvent(haze, shroudEv);
            Assert.That(shroudEv.Handled, Is.True);
            Assert.That(SComp<XenoPlasmaComponent>(haze).Plasma, Is.EqualTo(plasmaBefore - 75));
        });

        await Server.WaitRunTicks(10);

        await Server.WaitAssertion(() =>
        {
            var clouds = new List<EntityUid>();
            var query = SEntMan.EntityQueryEnumerator<CMUPathogenHazeCloudComponent>();
            while (query.MoveNext(out var uid, out _))
            {
                clouds.Add(uid);
                Assert.That(SEntMan.HasComponent<OccluderComponent>(uid), Is.True);
                Assert.That(SEntMan.HasComponent<MycotoxinInjectorComponent>(uid), Is.False,
                    "Haze Spore Shroud must obscure and slow without directly injecting embryos");
            }

            Assert.That(clouds.Count, Is.EqualTo(9), "Spore Shroud radius 1 should spawn a 3x3 cloud cluster");
            Assert.That(SEntMan.HasComponent<RMCBlindedComponent>(marine), Is.True);
            Assert.That(SEntMan.HasComponent<RMCSlowdownComponent>(marine), Is.True);
            Assert.That(SEntMan.HasComponent<VictimInfectedComponent>(marine), Is.False);
            Assert.That(SEntMan.HasComponent<MycotoxinExposureComponent>(marine), Is.False);
            Assert.That(SEntMan.HasComponent<RMCBlindedComponent>(friendly), Is.False);
            Assert.That(SEntMan.HasComponent<RMCSlowdownComponent>(friendly), Is.False);
        });
    }

    [Test]
    public async Task OvermindPhysicalFormUnlocksAtTierThreeAndCoreDestructionEjects()
    {
        var map = await Pair.CreateTestMap();
        EntityUid core = default;
        EntityUid archon = default;
        EntityUid overmindUid = default;
        TimeSpan origStart = default;
        var roundStartProp = typeof(SharedGameTicker).GetProperty(nameof(SharedGameTicker.RoundStartTimeSpan))!;

        await Server.WaitAssertion(() =>
        {
            var hives = Server.System<SharedXenoHiveSystem>();
            var maturing = Server.System<XenoMaturingSystem>();
            var hive = SSpawnAtPosition("CMUPathogenHive", map.GridCoords);
            core = SSpawnAtPosition("CMU14PathogenBlightCore", map.GridCoords);
            archon = SSpawnAtPosition("CMU14XenoArchon", map.GridCoords);
            hives.SetHive(core, hive);
            hives.SetHive(archon, hive);

            // Mature the Archon so we also verify core ejection preserves maturity
            maturing.Mature((archon, SComp<XenoMaturingComponent>(archon)));
        });

        await Server.WaitRunTicks(2);

        await Server.WaitAssertion(() =>
        {
            // Round time = 5 minutes (before Tier 3 unlock at 15 minutes)
            var ticker = Server.System<GameTicker>();
            origStart = (TimeSpan) roundStartProp.GetValue(ticker)!;
            roundStartProp.SetValue(ticker, SGameTiming.CurTime - TimeSpan.FromMinutes(5));

            // Merge Archon directly into the Blight Core -> becomes Overmind in Eye form
            var mergeDoAfter = new CMUXenoBlightCoreDirectMergeDoAfterEvent();
            var doAfterArgs = new DoAfterArgs(SEntMan, archon, TimeSpan.FromSeconds(5), mergeDoAfter, core, target: core);
            mergeDoAfter.DoAfter = new DoAfter(0, doAfterArgs, TimeSpan.Zero);
            SEntMan.EventBus.RaiseLocalEvent(core, mergeDoAfter);
            Assert.That(mergeDoAfter.Handled, Is.True);
        });

        await Server.WaitRunTicks(3);

        await Server.WaitAssertion(() =>
        {
            var query = SEntMan.EntityQueryEnumerator<CMUXenoOvermindComponent>();
            Assert.That(query.MoveNext(out overmindUid, out var overmindComp), Is.True);
            Assert.That(overmindComp!.PreviousCasteName, Does.Contain("Archon"));
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(overmindUid).EntityName, Does.Contain("Overmind"));
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(overmindUid).EntityName, Does.Not.Contain("Archon"));
            Assert.That(SComp<CMUXenoOvermindAppearanceComponent>(overmindUid).Incorporeal, Is.True);

            // At 5 minutes (< 15m Tier 3 unlock), ChangeForm to physical must be blocked
            var blockedEv = new CMUXenoOvermindChangeFormActionEvent();
            SEntMan.EventBus.RaiseLocalEvent(overmindUid, blockedEv);
            Assert.That(blockedEv.Handled, Is.False,
                "Overmind must stay anchored in Eye form before Tier 3 unlocks at 15 minutes");

            // Advance round duration past Tier 3 unlock (15 minutes) -> ChangeForm succeeds
            var ticker = Server.System<GameTicker>();
            typeof(SharedGameTicker).GetProperty(nameof(SharedGameTicker.RoundStartTimeSpan))!
                .SetValue(ticker, SGameTiming.CurTime - TimeSpan.FromMinutes(15));

            var allowedEv = new CMUXenoOvermindChangeFormActionEvent();
            SEntMan.EventBus.RaiseLocalEvent(overmindUid, allowedEv);
            Assert.That(allowedEv.Handled, Is.True,
                "Overmind must be allowed to manifest physical form once Tier 3 unlocks");

            // Destroying the last Blight Core ejects Overmind back into its previous Mature Archon
            // instead of killing it (CMSS13 PR #13560 parity)
            SEntMan.DeleteEntity(core);
        });

        await Server.WaitRunTicks(3);

        await Server.WaitAssertion(() =>
        {
            var mobState = Server.System<MobStateSystem>();
            var archonQuery = SEntMan.EntityQueryEnumerator<CMUXenoArchonComponent>();
            Assert.That(archonQuery.MoveNext(out var ejectedArchon, out _), Is.True,
                "Destroying the last Blight Core must eject the Overmind back into its previous caste");
            Assert.That(mobState.IsAlive(ejectedArchon), Is.True);
            Assert.That(SEntMan.HasComponent<XenoMaturingComponent>(ejectedArchon), Is.False,
                "Ejected Archon must retain maturity");

            roundStartProp.SetValue(Server.System<GameTicker>(), origStart);
        });
    }

    [Test]
    public async Task MycelialFogPillarSpawnsHarmlessFogSmothersFireAndClearsOnDestruction()
    {
        var map = await Pair.CreateTestMap();
        EntityUid pillar = default;
        EntityUid marine = default;
        EntityUid friendly = default;
        EntityUid tileFire = default;
        TimeSpan initialFireDuration = default;

        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = -3; x <= 3; x++)
            {
                for (var y = -3; y <= 3; y++)
                    maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);
            }

            var hives = Server.System<SharedXenoHiveSystem>();
            var flammable = Server.System<FlammableSystem>();
            var hive = SSpawnAtPosition("CMUPathogenHive", map.GridCoords);
            pillar = SSpawnAtPosition("CMU14PathogenFogPillar", map.GridCoords);
            hives.SetHive(pillar, hive);

            var pillarComp = SComp<CMUPathogenFogPillarComponent>(pillar);
            Assert.That(pillarComp.SpawnedClouds.Count, Is.GreaterThan(1),
                "Mycelial Fog Pillar must spawn spore fog clouds around itself");

            foreach (var cloud in pillarComp.SpawnedClouds)
            {
                Assert.That(SEntMan.HasComponent<CMUPathogenFogPillarCloudComponent>(cloud), Is.True);
                Assert.That(SEntMan.HasComponent<MycotoxinInjectorComponent>(cloud), Is.False,
                    "Fog Pillar clouds must be harmless and not inject embryos");
            }

            // Spawn a burning marine, a friendly Pathogen, and a ground tile fire inside the fog
            marine = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(1, 0)));
            flammable.AdjustFireStacks(marine, 4f, ignite: true);
            Assert.That(SComp<FlammableComponent>(marine).OnFire, Is.True);

            friendly = SSpawnAtPosition("CMU14XenoNeophyte", map.GridCoords.Offset(new Vector2(1, 0)));
            hives.SetHive(friendly, hive);

            tileFire = SSpawnAtPosition("CMUTileFirePhoron", map.GridCoords.Offset(new Vector2(0, 1)));
            initialFireDuration = SComp<TileFireComponent>(tileFire).Duration;
        });

        await Pair.RunSeconds(2.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<FlammableComponent>(marine).FireStacks, Is.LessThan(4f),
                "Fog Pillar must smother fire stacks on burning mobs inside the fog");
            Assert.That(SEntMan.HasComponent<RMCBlindedComponent>(marine), Is.True,
                "Non-Pathogen mobs standing in the fog must have obscured vision");
            Assert.That(SEntMan.HasComponent<VictimInfectedComponent>(marine), Is.False,
                "Fog Pillar clouds must not infect marines");
            Assert.That(SEntMan.HasComponent<RMCBlindedComponent>(friendly), Is.False,
                "Friendly Pathogen must not be vision-obscured by their own Fog Pillar");

            var fireStillExists = !SEntMan.Deleted(tileFire);
            if (fireStillExists)
            {
                Assert.That(SComp<TileFireComponent>(tileFire).Duration, Is.LessThan(initialFireDuration),
                    "Fog Pillar must reduce the duration of ground tile fires inside the fog");
            }

            // Destroying the Fog Pillar must clean up all its fog clouds
            SEntMan.DeleteEntity(pillar);
        });

        await Server.WaitRunTicks(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Count<CMUPathogenFogPillarCloudComponent>(), Is.EqualTo(0),
                "All Fog Pillar clouds must be cleaned up when the pillar is destroyed");
        });
    }

    [Test]
    public async Task FogPillarConstructionNodeCompletesInOpenSpace()
    {
        var map = await Pair.CreateTestMap();
        EntityUid hive = default;
        EntityUid builder = default;
        EntityUid node = default;

        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = -2; x <= 2; x++)
            {
                for (var y = -2; y <= 2; y++)
                    maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);
            }

            var hiveSys = Server.System<SharedXenoHiveSystem>();
            var plasmaSys = Server.System<XenoPlasmaSystem>();
            var doAfterSys = Server.System<SharedDoAfterSystem>();
            hive = SSpawnAtPosition("CMUPathogenHive", map.GridCoords);

            var weeds = SSpawnAtPosition("CMU14XenoMyceliumHiveWeeds", map.GridCoords);
            hiveSys.SetHive(weeds, hive);

            node = SSpawnAtPosition("CMU14PathogenFogPillarConstructionNode", map.GridCoords);
            hiveSys.SetHive(node, hive);

            builder = SSpawnAtPosition("CMU14XenoConditor", map.GridCoords.Offset(new Vector2(1, 0)));
            hiveSys.SetHive(builder, hive);

            var plasma = SComp<XenoPlasmaComponent>(builder);
            plasmaSys.RegenPlasma((builder, plasma), plasma.MaxPlasma);

            var started = doAfterSys.TryStartDoAfter(new DoAfterArgs(
                SEntMan,
                builder,
                TimeSpan.FromSeconds(0.1f),
                new XenoConstructionAddPlasmaDoAfterEvent(),
                builder,
                node));
            Assert.That(started, Is.True, "DoAfter to add plasma to Fog Pillar construction node must start");
        });

        await Pair.RunSeconds(0.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(node), Is.True,
                "Fog Pillar construction node must be consumed upon completion in open space (must not self-block on HiveConstructionLimited)");
            Assert.That(SEntMan.Count<CMUPathogenFogPillarComponent>(), Is.EqualTo(1),
                "Completing the Fog Pillar construction node must spawn the finished Fog Pillar");
            Assert.That(SEntMan.Count<CMUPathogenFogPillarCloudComponent>(), Is.GreaterThan(0),
                "Finished Fog Pillar must emit fog clouds");
        });
    }

    [Test]
    public async Task OvermindEyeSurgesPlasmaAndPhysicalDrainsToCollapse()
    {
        var map = await Pair.CreateTestMap();
        EntityUid overmindUid = default;
        EntityUid coreUid = default;

        await Server.WaitAssertion(() =>
        {
            var hives = Server.System<SharedXenoHiveSystem>();
            var plasmaSys = Server.System<XenoPlasmaSystem>();
            var hive = SSpawnAtPosition("CMUPathogenHive", map.GridCoords);
            coreUid = SSpawnAtPosition("CMU14PathogenBlightCore", map.GridCoords);
            hives.SetHive(coreUid, hive);

            overmindUid = SSpawnAtPosition("CMU14XenoOvermind", map.GridCoords.Offset(new Vector2(3, 0)));
            hives.SetHive(overmindUid, hive);

            var overmind = SComp<CMUXenoOvermindComponent>(overmindUid);
            overmind.LinkedCore = coreUid;
            overmind.PhysicalFormUnlockAt = TimeSpan.Zero;

            var plasma = SComp<XenoPlasmaComponent>(overmindUid);
            plasmaSys.TryRemovePlasma((overmindUid, plasma), plasma.Plasma - FixedPoint2.New(500));
        });

        await Pair.RunSeconds(2.2f);

        await Server.WaitAssertion(() =>
        {
            var plasma = SComp<XenoPlasmaComponent>(overmindUid);
            var currentPlasma = plasma.Plasma;
            Assert.That(currentPlasma, Is.GreaterThan(FixedPoint2.New(500)),
                "Overmind in Eye form must gain bonus plasma regen");

            // Drop plasma to 30 and switch into Physical form away from the core
            var plasmaSys = Server.System<XenoPlasmaSystem>();
            plasmaSys.TryRemovePlasma((overmindUid, plasma), plasma.Plasma - FixedPoint2.New(30));

            var appearance = SComp<CMUXenoOvermindAppearanceComponent>(overmindUid);
            appearance.Incorporeal = false;
            var toPhysical = new CMUXenoOvermindFormChangedEvent(false);
            SEntMan.EventBus.RaiseLocalEvent(overmindUid, ref toPhysical);
        });

        await Pair.RunSeconds(3.2f);

        await Server.WaitAssertion(() =>
        {
            var appearance = SComp<CMUXenoOvermindAppearanceComponent>(overmindUid);
            var overmind = SComp<CMUXenoOvermindComponent>(overmindUid);
            var plasma = SComp<XenoPlasmaComponent>(overmindUid);
            var xform = Server.System<SharedTransformSystem>();

            Assert.That(appearance.Incorporeal, Is.True,
                "Overmind must automatically collapse back into Eye form when Physical form drains plasma to 0");
            Assert.That(
                (xform.GetWorldPosition(overmindUid) - xform.GetWorldPosition(coreUid)).Length(),
                Is.LessThan(0.5f),
                "Collapsing out of Physical form must return the Overmind to its linked Blight Core");
            Assert.That(overmind.NextPhysicalFormAt, Is.GreaterThan(Server.ResolveDependency<IGameTiming>().CurTime),
                "Collapsing out of Physical form must start the manifest cooldown");

            // Give plasma back and verify cooldown still blocks immediate re-manifest
            Server.System<XenoPlasmaSystem>().RegenPlasma((overmindUid, plasma), 500);
            var ev = new CMUXenoOvermindChangeFormActionEvent();
            SEntMan.EventBus.RaiseLocalEvent(overmindUid, ev);
            Assert.That(ev.Handled, Is.False,
                "Manifest cooldown must prevent immediately re-entering Physical form");
        });
    }
}
