using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.CorporateWork;
using Content.Shared.CMU14.CorporateWork;
using Content.Shared.Inventory;
using Content.Shared.Roles;
using Content.Shared.Station;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.CorporateWork;

/// <summary>
///     Office workers start with a stock pager clipped to their suit, and it pages them, not
///     whoever is standing nearby, about the company's own stock.
/// </summary>
[TestFixture]
[TestOf(typeof(CMUMarketsSystem))]
public sealed class CMUStockPagerTest : GameTest
{
    [Test]
    public async Task OfficeWorkersWearAPagerThatFollowsTheCompanyStock()
    {
        var map = await Pair.CreateTestMap();
        var session = ServerSession!;

        await Server.WaitAssertion(() =>
        {
            var worker = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            var bystander = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            var job = SProtoMan.Index<JobPrototype>("CMUJobCorporateExecutive");
            Server.System<SharedStationSpawningSystem>().EquipStartingGear(worker, SProtoMan.Index<StartingGearPrototype>(job.StartingGear!));
            Server.PlayerMan.SetAttachedEntity(session, worker);

            var markets = Server.System<CMUMarketsSystem>();
            var pager = SEntMan.EntityQuery<CMUStockPagerComponent>().Single().Owner;

            // Clipped onto the suit, not left in a hand.
            Assert.That(Server.System<InventorySystem>().TryGetSlotEntity(worker, "jumpsuit", out var suit), Is.True);
            Assert.That(SEntMan.GetComponent<TransformComponent>(pager).ParentUid, Is.EqualTo(suit));

            Assert.That(markets.GetPagerWearer(pager), Is.EqualTo(worker));
            Assert.That(markets.GetPagerWearer(pager), Is.Not.EqualTo(bystander));

            var listings = markets.GetPagerListings(worker);
            Assert.That(listings, Is.Not.Empty, "The pager follows nothing.");
            Assert.That(SProtoMan.Index<CMUMarketCommodityPrototype>(listings[0]).RoundForces, Does.Contain(CMUMarketsSystem.CorporateForce),
                "The pager doesn't follow the company's own stock first.");
        });
    }
}
