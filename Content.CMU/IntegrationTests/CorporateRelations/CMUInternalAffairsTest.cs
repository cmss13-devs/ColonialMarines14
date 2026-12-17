using System.Linq;
using Content.Server.CMU14.CorporateRelations;
using Content.Server.CMU14.CorporateWork;
using Content.Server.CMU14.Ops.ThirdParty;
using Content.Shared.Access.Systems;
using Content.Shared.CMU14.ColonyEconomy;
using Content.Shared.CMU14.CorporateRelations;
using Content.Shared.GameTicking;
using Content.Shared.Roles;
using Content.Shared.Station;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.CorporateRelations;

/// <summary>
///     Internal Affairs can't be bought; head office sends it, once, when WY's share price collapses
///     (but not over a withdrawal). Its auditors can suspend the Liaison, who then has no access.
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
    public async Task SuspendedLiaisonHasNoAccessUntilReinstated()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var liaison = entities.SpawnEntity("CMMobHuman", map.GridCoords);
            var bystander = entities.SpawnEntity("CMMobHuman", map.GridCoords);
            var job = server.ProtoMan.Index<JobPrototype>("AU14JobCivilianCorporateLiaison");
            server.System<SharedStationSpawningSystem>().EquipStartingGear(liaison, server.ProtoMan.Index<StartingGearPrototype>(job.StartingGear!));
            var terminal = entities.SpawnEntity("CMUCorporateMarketsTerminal", map.GridCoords);

            var access = server.System<AccessReaderSystem>();
            var suspension = server.System<CMULiaisonSuspensionSystem>();
            Assert.That(access.IsAllowed(liaison, terminal), Is.True, "The Liaison can't use WY machines to begin with.");

            Assert.That(suspension.Suspend(liaison, "Auditor"), Is.True);
            Assert.That(access.IsAllowed(liaison, terminal), Is.False, "A suspended Liaison kept their access.");

            Assert.That(suspension.Reinstate(liaison), Is.True);
            Assert.That(access.IsAllowed(liaison, terminal), Is.True, "A reinstated Liaison didn't get their access back.");

            // Only Internal Affairs can suspend anyone.
            Assert.That(server.System<CMUInternalAffairsSystem>().CanSuspend(bystander, liaison), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
