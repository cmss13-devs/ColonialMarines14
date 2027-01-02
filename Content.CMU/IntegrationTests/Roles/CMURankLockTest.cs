using System.Linq;
using Content.Shared._RMC14.Marines.Roles.Ranks;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Roles;
using Content.Shared.Station;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using Content.Shared.CMU14.Roles.Ranks;
using Content.Shared.UserInterface;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Roles;

[TestFixture]
[TestOf(typeof(CMURankLockSystem))]
public sealed class CMURankLockTest
{
    private const string Console = "AU14CorporateConsole";
    private const string Dummy = "CMURankLockTestDummy";
    private const string IdCard = "CMUIDCardCorporateExecutive";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: CMURankLockTestDummy
  components:
  - type: CMURankLock
    allowedRanks:
    - RMCRankWeYaExecutiveSpecialist
";

    // The corporate console opens for Executive Specialist (WYC5) and up.
    [TestCase("RMCRankWeYaTrainee", false)]
    [TestCase("RMCRankWeYaSeniorExecutive", false)]
    [TestCase("CMURankWeYuLegalSupervisor", false)]
    [TestCase("RMCRankWeYaExecutiveSpecialist", true)]
    [TestCase("RMCRankWeYaExecutiveSupervisor", true)]
    [TestCase("RMCRankWeYaDivisionManager", true)]
    [TestCase("RMCRankWeYaChiefExecutive", true)]
    public async Task CorporateConsoleOpensForWYC5AndAbove(string rank, bool allowed)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var console = entities.SpawnEntity(Console, map.GridCoords);
            var user = SpawnWithId(server, map);
            try
            {
                server.System<SharedRankSystem>().SetRank(user, rank);

                Assert.That(server.System<CMURankLockSystem>().HasAccess(console, user), Is.EqualTo(allowed));
            }
            finally
            {
                entities.DeleteEntity(console);
                entities.DeleteEntity(user);
            }
        });
        await pair.CleanReturnAsync();
    }

    // The console has other open checks (power, ID access), so the lock's own cancel is tested in isolation.
    [TestCase("RMCRankWeYaSeniorExecutive", true)]
    [TestCase("RMCRankWeYaExecutiveSpecialist", false)]
    public async Task OpenAttemptIsCancelledBelowRank(string rank, bool cancelled)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var dummy = entities.SpawnEntity(Dummy, map.GridCoords);
            var user = SpawnWithId(server, map);
            try
            {
                server.System<SharedRankSystem>().SetRank(user, rank);
                var attempt = new ActivatableUIOpenAttemptEvent(user, true);
                entities.EventBus.RaiseLocalEvent(dummy, attempt);
                Assert.That(attempt.Cancelled, Is.EqualTo(cancelled));
            }
            finally
            {
                entities.DeleteEntity(dummy);
                entities.DeleteEntity(user);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task UserWithoutRankIsDenied()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var console = entities.SpawnEntity(Console, map.GridCoords);
            var user = entities.SpawnEntity("CMMobHuman", map.GridCoords);
            try
            {
                server.System<SharedRankSystem>().ClearRank(user);
                Assert.That(server.System<CMURankLockSystem>().HasAccess(console, user), Is.False);
            }
            finally
            {
                entities.DeleteEntity(console);
                entities.DeleteEntity(user);
            }
        });
        await pair.CleanReturnAsync();
    }

    // Admins in aghost have no rank but still need the corporate console.
    [TestCase("AU14CorporateConsole")]
    public async Task AdminGhostBypassesRankLock(string console)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var uid = entities.SpawnEntity(console, map.GridCoords);
            var ghost = entities.SpawnEntity("AdminObserver", map.GridCoords);
            try
            {
                Assert.That(entities.HasComponent<CMURankLockComponent>(uid), $"{console} is not rank-locked.");
                Assert.That(server.System<CMURankLockSystem>().HasAccess(uid, ghost));
            }
            finally
            {
                entities.DeleteEntity(uid);
                entities.DeleteEntity(ghost);
            }
        });
        await pair.CleanReturnAsync();
    }

    private static EntityUid SpawnWithId(RobustIntegrationTest.ServerIntegrationInstance server, TestMapData map)
    {
        var user = server.EntMan.SpawnEntity("CMMobHuman", map.GridCoords);
        server.System<SharedHandsSystem>().TryPickupAnyHand(user, server.EntMan.SpawnEntity(IdCard, map.GridCoords));
        return user;
    }

    // The rank goes with the ID card: whoever carries it gets its access, and its owner without it doesn't.
    [Test]
    public async Task RankGoesWithTheIdCard()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var hands = server.System<SharedHandsSystem>();
            var locks = server.System<CMURankLockSystem>();
            var console = entities.SpawnEntity(Console, map.GridCoords);
            var owner = SpawnWithId(server, map);
            var other = entities.SpawnEntity("CMMobHuman", map.GridCoords);
            try
            {
                server.System<SharedRankSystem>().SetRank(owner, "RMCRankWeYaExecutiveSpecialist");
                Assert.That(locks.HasAccess(console, owner), Is.True, "The owner can't use their own rank.");

                var card = hands.EnumerateHeld(owner).Single();
                hands.TryDrop(owner, card);
                Assert.That(locks.HasAccess(console, owner), Is.False, "The owner kept the rank without their ID.");

                hands.TryPickupAnyHand(other, card);
                Assert.That(locks.HasAccess(console, other), Is.True, "Carrying the ID didn't carry its rank.");
            }
            finally
            {
                entities.DeleteEntity(console);
                entities.DeleteEntity(owner);
                entities.DeleteEntity(other);
            }
        });
        await pair.CleanReturnAsync();
    }

    // A rank set before the starting gear is handed out still ends up on the ID card.
    [Test]
    public async Task RankSetBeforeTheGearReachesTheId()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var user = entities.SpawnEntity("CMMobHuman", map.GridCoords);
            var console = entities.SpawnEntity(Console, map.GridCoords);
            try
            {
                server.System<SharedRankSystem>().SetRank(user, "RMCRankWeYaExecutiveSpecialist");
                server.System<SharedStationSpawningSystem>().EquipStartingGear(user, server.ProtoMan.Index<StartingGearPrototype>("CMUGearCorporateExecutive"));
                Assert.That(server.System<CMURankLockSystem>().HasAccess(console, user), Is.True);
            }
            finally
            {
                entities.DeleteEntity(console);
                entities.DeleteEntity(user);
            }
        });
        await pair.CleanReturnAsync();
    }
}
