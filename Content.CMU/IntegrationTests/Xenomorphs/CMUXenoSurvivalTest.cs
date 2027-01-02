using System.Linq;
using System.Numerics;
using System.Text.Json;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Xenomorphs.Runner;
using Content.Server.GameTicking;
using Content.Shared._RMC14.Atmos;
using Content.Shared._RMC14.Marines;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.Plasma;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.ContentPack;
using Robust.Shared.Map;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.CMU14.Xenomorphs;

public sealed class CMUXenoSurvivalTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private CMURunnerCombatComponent Brain(EntityUid uid) => SEntMan.GetComponent<CMURunnerCombatComponent>(uid);
    private TimeSpan Now => Server.Resolve<IGameTiming>().CurTime;

    private EntityUid Marine(EntityCoordinates position)
    {
        var marine = SSpawnAtPosition("CMMobHuman", position);
        SEntMan.EnsureComponent<MarineComponent>(marine).Faction = "govfor";
        return marine;
    }

    private void Hit(EntityUid uid, int amount, EntityUid? origin = null) =>
        Server.System<DamageableSystem>().TryChangeDamage(uid,
            new DamageSpecifier { DamageDict = { ["Blunt"] = amount } }, ignoreResistances: true, origin: origin);

    [TestCase("Warrior", false)]
    [TestCase("Ravager", false)]
    [TestCase("Runner", false)]
    [TestCase("Ravager", true)]
    public async Task CounterInReachWithoutGivingUpTheExit(string caste, bool wall)
    {
        var map = await Pair.CreateTestMap();
        var here = new EntityCoordinates(map.Grid, .5f, .5f);
        EntityUid uid = default, marine = default, node = default;
        await Server.WaitAssertion(() =>
        {
            for (var x = -4; x <= 9; x++)
            for (var y = -3; y <= 3; y++)
                Server.System<SharedMapSystem>().SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);
            if (wall) SSpawnAtPosition("WallXenoResinThick", here.Offset(-Vector2.UnitX));
        });
        await Pair.RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            var hive = SSpawnAtPosition("CMXenoHive", here);
            node = SSpawnAtPosition("XenoWeedsSource", here.Offset(Vector2.UnitX * 7));
            uid = SSpawnAtPosition($"CMUXeno{caste}NPC", here);
            foreach (var id in new[] { node, uid })
                Server.System<SharedXenoHiveSystem>().SetHive(id, hive);
            marine = Marine(here.Offset(-Vector2.UnitX * (wall ? 2 : 1)));
            Hit(uid, caste == "Runner" ? 90 : 190);
            var member = SEntMan.EnsureComponent<CMUCasteCoordinationComponent>(uid);
            member.Nest = node;
            member.Withdrawing = true;
            member.Departed = member.LastProgress = member.LastMoved = Now;
            member.LastStep = here.Position;
            member.ReturnRoute = new CasteReturnRoute { Blocked = true };
        });
        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            var member = SEntMan.GetComponent<CMUCasteCoordinationComponent>(uid);
            var brain = Brain(uid);
            var damage = Server.System<DamageableSystem>().GetTotalDamage(marine).Float();
            TestContext.Progress.WriteLine($"{caste} blocked LOS={wall} claws={brain.LandedSlashes} damage={damage} {brain.PlanReason}");
            Assert.That(brain.ExitCounters > 0, Is.EqualTo(!wall));
            Assert.That(brain.LandedSlashes > 0, Is.EqualTo(!wall));
            Assert.That(damage > 0, Is.EqualTo(!wall));
            Assert.That(member.Withdrawing, Is.True);
            Assert.That(member.Nest, Is.EqualTo(node));
            Assert.That(brain.Target, Is.Not.EqualTo(marine));
            Assert.That(brain.AbilityUses.ContainsKey("ActionXenoLunge"), Is.False);
        });
        await Pair.RunSeconds(1);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<SharedTransformSystem>().GetMoverCoordinates(uid).Position.X, Is.GreaterThan(1.5f)));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task BoxedRavagerUsesClawsEvenWhenScissorCutCannotFire(bool plasma)
    {
        var map = await Pair.CreateTestMap();
        var corner = new EntityCoordinates(map.Grid, .5f, .5f);
        EntityUid uid = default, marine = default;
        await Server.WaitAssertion(() =>
        {
            for (var x = -3; x <= 9; x++)
            for (var y = -2; y <= 2; y++)
            {
                Server.System<SharedMapSystem>().SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);
                if (x is >= -2 and <= 1 && Math.Abs(y) <= 1 && (y != 0 || x is -2 or 1))
                    SSpawnAtPosition("CMWallSolaris", corner.Offset(new Vector2(x, y)));
            }
        });
        await Pair.RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            var hive = SSpawnAtPosition("CMXenoHive", corner);
            var node = SSpawnAtPosition("XenoWeedsSource", corner.Offset(Vector2.UnitX * 8));
            uid = SSpawnAtPosition("CMUXenoRavagerNPC", corner);
            foreach (var id in new[] { node, uid })
                Server.System<SharedXenoHiveSystem>().SetHive(id, hive);
            Hit(uid, 245);
            if (!plasma)
                Server.System<XenoPlasmaSystem>().SetPlasma((uid, SEntMan.GetComponent<XenoPlasmaComponent>(uid)), 0);
            marine = Marine(corner.Offset(-Vector2.UnitX));
            var member = SEntMan.EnsureComponent<CMUCasteCoordinationComponent>(uid);
            member.Nest = node;
            member.Withdrawing = true;
            member.Departed = member.LastProgress = member.LastMoved = Now;
            member.LastStep = corner.Position;
        });
        await Pair.RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            var brain = Brain(uid);
            var incidents = Server.System<CMURunnerCombatSystem>().RecentIncidents(SEntMan.GetNetEntity(uid)).ToArray();
            var damage = Server.System<DamageableSystem>().GetTotalDamage(marine).Float();
            var cuts = brain.AbilityUses.GetValueOrDefault("ActionXenoScissorCut");
            TestContext.Progress.WriteLine($"Boxed Ravager plasma={plasma} claws={brain.LandedSlashes} cuts={cuts} damage={damage} {string.Join(", ", incidents)}");
            Assert.That(brain.LandedSlashes, Is.Positive);
            Assert.That(damage, Is.Positive);
            Assert.That(cuts, Is.EqualTo(plasma ? 1 : 0));
            Assert.That(incidents.Any(line => line.Contains("FailedAbility")), Is.EqualTo(!plasma));
            Assert.That(brain.AbilityUses.ContainsKey("ActionXenoAssault"), Is.False);
        });
    }

    [Test]
    public async Task WoundedSpitterReturnsFireFromTheExitWithoutChanneling()
    {
        var map = await Pair.CreateTestMap();
        var here = new EntityCoordinates(map.Grid, .5f, .5f);
        EntityUid uid = default;
        await Server.WaitAssertion(() =>
        {
            for (var x = -6; x <= 10; x++)
            for (var y = -3; y <= 3; y++)
                Server.System<SharedMapSystem>().SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);
        });
        await Pair.RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            var hive = SSpawnAtPosition("CMXenoHive", here);
            var node = SSpawnAtPosition("XenoWeedsSource", here.Offset(Vector2.UnitX * 8));
            uid = SSpawnAtPosition("CMUXenoSpitterNPC", here);
            foreach (var id in new[] { node, uid })
                Server.System<SharedXenoHiveSystem>().SetHive(id, hive);
            var member = SEntMan.EnsureComponent<CMUCasteCoordinationComponent>(uid);
            member.Nest = node;
            member.Withdrawing = true;
            member.Departed = member.LastProgress = member.LastMoved = Now;
            member.LastStep = here.Position;
            var gun = Marine(here.Offset(-Vector2.UnitX * 4));
            Assert.That(Server.System<MobThresholdSystem>().TryGetIncapThreshold(uid, out var hp), Is.True);
            Hit(uid, (int) (hp!.Value.Float() * .55f), gun);
        });
        await Pair.RunSeconds(.6f);
        await Server.WaitAssertion(() =>
        {
            var brain = Brain(uid);
            Assert.That(brain.AbilityUses.GetValueOrDefault("ActionXenoSpit"), Is.EqualTo(1), brain.PlanReason);
            Assert.That(brain.AbilityUses.Keys.Any(id => id.StartsWith("ActionXenoSpray")), Is.False);
            Assert.That(brain.ExitCounters, Is.Positive);
            Assert.That(Server.System<SharedTransformSystem>().GetMoverCoordinates(uid).Position.X, Is.GreaterThan(here.Position.X));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ExposedRollHasAStrictDeadline(bool emergency)
    {
        var map = await Pair.CreateTestMap();
        var here = new EntityCoordinates(map.Grid, .5f, .5f);
        EntityUid unit = default;
        await Server.WaitAssertion(() =>
        {
            for (var x = -10; x <= 10; x++)
            for (var y = -4; y <= 4; y++)
                Server.System<SharedMapSystem>().SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);
            unit = SSpawnAtPosition("CMUXenoRavagerNPC", here);
        });
        await Pair.RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            var gun = Marine(here.Offset(Vector2.UnitX * -5));
            Hit(unit, emergency ? 370 : 18, gun);
            Brain(unit).NextFireCheck = default;
            Assert.That(Server.System<SharedRMCFlammableSystem>().Ignite(unit, 30, 30, 30), Is.True);
        });
        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            var brain = Brain(unit);
            Assert.That(brain.AbilityUses.ContainsKey("StopDropRoll"), Is.EqualTo(emergency), brain.PlanReason);
            Assert.That(brain.MovingFromFire, Is.EqualTo(!emergency), brain.PlanReason);
        });
        await Pair.RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            var brain = Brain(unit);
            Assert.That(brain.AbilityUses.GetValueOrDefault("StopDropRoll"), Is.EqualTo(1));
            var x = Server.System<SharedTransformSystem>().GetMoverCoordinates(unit).Position.X;
            TestContext.Progress.WriteLine($"Emergency={emergency} position={x} {brain.PlanReason}");
            if (!emergency) Assert.That(x, Is.GreaterThan(here.Position.X + .5f));
            Assert.That(Server.System<CMURunnerCombatSystem>().RecentIncidents(SEntMan.GetNetEntity(unit))
                .Any(line => line.Contains("RollUnderFire")), Is.True);
        });
    }

    [Test]
    public async Task RepeatedReversalsBreakTheLoopButOneDodgeDoesNot()
    {
        var map = await Pair.CreateTestMap();
        var here = new EntityCoordinates(map.Grid, .5f, .5f);
        EntityUid uid = default;
        await Server.WaitAssertion(() =>
        {
            for (var x = -1; x <= 4; x++)
                Server.System<SharedMapSystem>().SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);
            uid = SSpawnAtPosition("CMUXenoWarriorNPC", here);
            var member = SEntMan.EnsureComponent<CMUCasteCoordinationComponent>(uid);
            member.Withdrawing = true;
            member.NextSupport = Now + TimeSpan.FromSeconds(8);
        });
        await Pair.RunSeconds(.35f);
        for (var i = 1; i <= 4; i++)
        {
            await Server.WaitAssertion(() =>
                Server.System<SharedTransformSystem>().SetCoordinates(uid, here.Offset(Vector2.UnitX * (i % 2))));
            await Pair.RunSeconds(.35f);
            if (i == 2) await Server.WaitAssertion(() => Assert.That(Brain(uid).BreakStallUntil, Is.EqualTo(TimeSpan.Zero)));
        }
        await Server.WaitAssertion(() =>
        {
            Assert.That(Brain(uid).BreakStallUntil, Is.GreaterThan(Now));
            Assert.That(Server.System<CMURunnerCombatSystem>().RecentIncidents(SEntMan.GetNetEntity(uid))
                .Any(line => line.Contains("Reversing")), Is.True);
        });
    }

    [Test]
    public async Task ArchiveUnansweredFireAndRetreatDeathWithStreamingOff()
    {
        var map = await Pair.CreateTestMap();
        var here = new EntityCoordinates(map.Grid, .5f, .5f);
        var ai = Server.System<CMURunnerCombatSystem>();
        var data = Server.ResolveDependency<IResourceManager>().UserData;
        var path = new ResPath($"/cmu-xeno-diagnostics/round-{Server.System<GameTicker>().RoundId}.jsonl");
        EntityUid uid = default, shooter = default;
        await Server.WaitAssertion(() =>
        {
            for (var x = -9; x <= 11; x++)
                Server.System<SharedMapSystem>().SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);
            uid = SSpawnAtPosition("CMUXenoWarriorNPC", here);
            ai.SetTraceStream(false, null);
        });
        await Pair.RunSeconds(21);
        await Server.WaitAssertion(() =>
        {
            shooter = Marine(here.Offset(Vector2.UnitX * 9));
            var hive = SSpawnAtPosition("CMXenoHive", here);
            var node = SSpawnAtPosition("XenoWeedsSource", here.Offset(-Vector2.UnitX * 8));
            foreach (var id in new[] { node, uid })
                Server.System<SharedXenoHiveSystem>().SetHive(id, hive);
            var member = SEntMan.EnsureComponent<CMUCasteCoordinationComponent>(uid);
            member.Nest = node;
            member.Departed = member.LastProgress = member.LastMoved = Now;
            member.Withdrawing = true;
            member.NextSupport = Now + TimeSpan.FromSeconds(6);
            member.ReturnRoute = new CasteReturnRoute { Blocked = true };
        });
        for (var i = 0; i < 5; i++)
        {
            await Server.WaitAssertion(() => Hit(uid, 6, shooter));
            await Pair.RunSeconds(.4f);
        }
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<CMUCasteCoordinationComponent>(uid).Withdrawing, Is.True, Brain(uid).PlanReason);
            var state = Server.System<MobStateSystem>();
            state.ChangeMobState(uid, MobState.Critical);
            state.ChangeMobState(uid, MobState.Dead);
        });
        await Pair.RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            Assert.That(data.Exists(path), Is.True);
            var rows = data.ReadAllText(path).Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToArray();
            var kinds = rows.Select(row => row.GetProperty("incidents").GetString()!).ToArray();
            Assert.That(kinds.Count(s => s.Contains("UnansweredFire")), Is.EqualTo(1));
            Assert.That(kinds.Any(s => s.Contains("Stalled")), Is.True);
            TestContext.Progress.WriteLine($"Archive events: {string.Join(", ", kinds)}");
            Assert.That(kinds.Any(s => s.Contains("DeathRetreating")), Is.True, string.Join(", ", kinds));
            var death = rows.Single(row => row.GetProperty("incidents").GetString()!.Contains("DeathRetreating"));
            Assert.That(death.GetProperty("incidents").GetString(), Does.Contain("DeathWithoutHit"));
            Assert.That(death.GetProperty("samples").GetArrayLength(), Is.InRange(8, 84));
            Assert.That(death.GetProperty("samples").ToString(), Does.Contain("damageIn=6.0"));
            Assert.That(ai.RecentIncidents(null).Any(), Is.True);
        });
    }
}
