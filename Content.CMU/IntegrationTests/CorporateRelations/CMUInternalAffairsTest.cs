using System.Linq;
using Content.Server.CMU14.CorporateRelations;
using Content.Server.CMU14.CorporateWork;
using Content.Server.CMU14.Ops.ThirdParty;
using Content.Shared.Access.Systems;
using Content.Shared.CMU14.ColonyEconomy;
using Content.Shared.CMU14.CorporateRelations;
using Content.Shared.GameTicking;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Content.Shared.Station;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.CorporateRelations;

/// <summary>
///     Internal Affairs can't be bought; head office sends it, once, when WY's share price collapses
///     (but not over a withdrawal). Its auditors' tablet lists WY staff and suspends any of them,
///     who then have no access until reinstated.
/// </summary>
[TestFixture]
[TestOf(typeof(CMUCorporateRelationsSystem))]
public sealed class CMUInternalAffairsTest
{
    [Test]
    public async Task InternalAffairsCantBeBoughtFromTheConsole()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var console = server.ProtoMan.Index<EntityPrototype>("AU14CorporateConsole");
            Assert.That(console.TryGetComponent<CorporateConsoleComponent>(out var comp, server.EntMan.ComponentFactory), Is.True);
            Assert.That(comp!.CallableParties.Keys, Does.Not.Contain(CMUCorporateRelationsSystem.InternalAffairsTeam));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ShareCollapseSendsInternalAffairsOnce()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var relations = server.System<CMUCorporateRelationsSystem>();
            var markets = server.System<CMUMarketsSystem>();
            var thirdParties = server.System<ThirdPartySystem>();
            int Queued() => thirdParties.GetQueuedThirdParties().Count(p => p.ID == CMUCorporateRelationsSystem.InternalAffairsTeam);

            // Pulling out of the colony tanks the stock, but that's head office's own call.
            entities.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            markets.GetPrice(CMUCorporateRelationsSystem.CompanyStock);
            var before = Queued();
            relations.Withdraw();
            Assert.That(relations.CheckCompanyStock(), Is.False);
            Assert.That(Queued(), Is.EqualTo(before), "A withdrawal brought in Internal Affairs.");

            // A small dip is nothing to worry about.
            entities.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            markets.GetPrice(CMUCorporateRelationsSystem.CompanyStock);
            markets.Shock(CMUCorporateRelationsSystem.CompanyStock, -CMUCorporateRelationsSystem.InternalAffairsStockDrop / 2);
            Assert.That(relations.CheckCompanyStock(), Is.False);

            // A collapse brings them in, once.
            markets.Shock(CMUCorporateRelationsSystem.CompanyStock, -CMUCorporateRelationsSystem.InternalAffairsStockDrop);
            Assert.That(relations.CheckCompanyStock(), Is.True);
            Assert.That(relations.InternalAffairsCalled, Is.True);
            Assert.That(Queued(), Is.EqualTo(before + 1));
            Assert.That(relations.CheckCompanyStock(), Is.False);
            Assert.That(Queued(), Is.EqualTo(before + 1), "Internal Affairs was sent twice.");
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AuditorsCanSuspendAnyWYStaffFromTheTablet()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var mind = server.System<SharedMindSystem>();
            var roles = server.System<SharedRoleSystem>();
            var ia = server.System<CMUInternalAffairsSystem>();
            var access = server.System<AccessReaderSystem>();
            var gear = server.System<SharedStationSpawningSystem>();

            // Test servers are reused: everyone hired here is let go at the end.
            var hired = new List<EntityUid>();
            EntityUid Hire(string jobId)
            {
                var mob = entities.SpawnEntity("CMMobHuman", map.GridCoords);
                var job = server.ProtoMan.Index<JobPrototype>(jobId);
                gear.EquipStartingGear(mob, server.ProtoMan.Index<StartingGearPrototype>(job.StartingGear!));
                var mindId = mind.CreateMind(null, jobId);
                mind.TransferTo(mindId, mob);
                roles.MindAddJobRole(mindId, jobPrototype: jobId);
                hired.Add(mob);
                hired.Add(mindId);
                return mob;
            }

            var liaison = Hire("AU14JobCivilianCorporateLiaison");
            var officeWorker = Hire("CMUJobCorporateExecutive");
            var colonist = Hire("AU14JobCivilianColonist");
            var auditor = Hire("CMUJobWYIAAuditor");
            entities.EnsureComponent<CMUInternalAffairsComponent>(auditor);
            var terminal = entities.SpawnEntity("CMUCorporateMarketsTerminal", map.GridCoords);

            // Nobody playing them yet (or spawned in by an admin): their ID says who they work for.
            var unplayed = entities.SpawnEntity("CMMobHuman", map.GridCoords);
            gear.EquipStartingGear(unplayed, server.ProtoMan.Index<StartingGearPrototype>("CMUGearCorporateExecutive"));
            hired.Add(unplayed);

            // The tablet lists WY staff with their job, not colonists or the auditors themselves.
            var staff = ia.GetStaff();
            var listed = staff.Select(s => entities.GetEntity(s.Entity)).ToList();
            Assert.That(listed, Does.Contain(liaison).And.Contain(officeWorker).And.Contain(unplayed));
            Assert.That(listed, Does.Not.Contain(colonist).And.Not.Contain(auditor));
            Assert.That(staff.All(s => s.Job.Length > 0 && s.Department.Length > 0), "A listed staff member has no job or department.");

            // Anyone on the list can be suspended, losing all access, and reinstated.
            Assert.That(access.IsAllowed(officeWorker, terminal), Is.True, "Office workers can't use WY machines to begin with.");
            ia.Suspend(auditor, officeWorker);
            Assert.That(access.IsAllowed(officeWorker, terminal), Is.False, "A suspended office worker kept their access.");
            Assert.That(ia.GetStaff().Single(s => entities.GetEntity(s.Entity) == officeWorker).Suspended, Is.True);
            ia.Reinstate(auditor, officeWorker);
            Assert.That(access.IsAllowed(officeWorker, terminal), Is.True, "A reinstated office worker didn't get their access back.");

            ia.Suspend(auditor, liaison);
            Assert.That(access.IsAllowed(liaison, terminal), Is.False, "A suspended Liaison kept their access.");

            // Only auditors can suspend, and only WY staff.
            ia.Suspend(officeWorker, liaison);
            ia.Suspend(auditor, colonist);
            Assert.That(server.System<CMUCorporateSuspensionSystem>().IsSuspended(colonist), Is.False, "Internal Affairs suspended a colonist.");
            Assert.That(ia.CanSuspend(officeWorker, liaison), Is.False);

            foreach (var uid in hired)
                entities.DeleteEntity(uid);
        });
        await pair.CleanReturnAsync();
    }
}
