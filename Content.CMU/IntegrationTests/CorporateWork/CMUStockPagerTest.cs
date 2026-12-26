using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.ColonyEconomy;
using Content.Server.CMU14.CorporateWork;
using Content.Shared.CMU14.CorporateWork;
using Content.Shared.GameTicking;
using Content.Shared.Inventory;
using Content.Shared.Roles;
using Content.Shared.Station;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Content.Shared.Hands.EntitySystems;

namespace Content.IntegrationTests.CMU14.CorporateWork;

/// <summary>
///     Office workers start with a stock pager clipped to their suit. It pages them, not whoever
///     is standing nearby, and follows WY's own stock and what the company holds on the market,
///     including the dividends it collects.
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

            var listings = markets.GetPagerListings();
            Assert.That(listings, Is.Not.Empty, "The pager follows nothing.");
            Assert.That(SProtoMan.Index<CMUMarketCommodityPrototype>(listings[0]).RoundForces, Does.Contain(CMUMarketsSystem.CorporateForce),
                "The pager doesn't follow the company's own stock first.");
        });
    }

    [Test]
    public async Task PagerFollowsWhatTheCompanyHoldsAndItsDividends()
    {
        var map = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            // The market lives for the whole round, and test servers are reused between tests.
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            var markets = Server.System<CMUMarketsSystem>();
            var terminal = SEntMan.SpawnEntity("CMUCorporateMarketsTerminal", map.GridCoords);
            SEntMan.SpawnEntity("AU14CorporateConsole", map.GridCoords);
            Server.System<CorporateConsoleSystem>().AddToCorporateBudget(50000);

            const string goods = "CMUMarketTitanium";
            Assert.That(markets.GetPagerListings(), Does.Not.Contain(goods));

            var trader = markets.GetTrader((terminal, SEntMan.GetComponent<CMUMarketsTerminalComponent>(terminal)), terminal)!;
            Assert.That(markets.TryTrade(goods, 40, true, trader, terminal, terminal), Is.Not.Null);
            Assert.That(markets.GetPagerListings(), Does.Contain(goods), "The pager doesn't follow what WY bought.");

            var (collectedBefore, perMinute) = markets.GetCorporateDividends();
            Assert.That(perMinute, Is.GreaterThan(0), "WY's holdings pay no dividend.");
            markets.PayDividends();
            Assert.That(markets.GetCorporateDividends().Collected, Is.EqualTo(collectedBefore + perMinute),
                "The pager doesn't count what WY collected.");

            Assert.That(markets.TryTrade(goods, 40, false, trader, terminal, terminal), Is.Not.Null);
            Assert.That(markets.GetPagerListings(), Does.Not.Contain(goods), "The pager still follows what WY sold.");
        });
    }

    [Test]
    public async Task PagerPassesOnRisingStoriesAboutWhatWYDoesntHold()
    {
        var map = await Pair.CreateTestMap();
        var session = ServerSession!;

        await Server.WaitAssertion(() =>
        {
            // The market lives for the whole round, and test servers are reused between tests.
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            var markets = Server.System<CMUMarketsSystem>();
            var terminal = SEntMan.SpawnEntity("CMUCorporateMarketsTerminal", map.GridCoords);
            SEntMan.SpawnEntity("AU14CorporateConsole", map.GridCoords);
            Server.System<CorporateConsoleSystem>().AddToCorporateBudget(50000);

            var worker = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            Server.PlayerMan.SetAttachedEntity(session, worker);
            var pagerUid = SEntMan.SpawnEntity("CMUStockPager", map.GridCoords);
            Server.System<SharedHandsSystem>().TryPickupAnyHand(worker, pagerUid);
            var pager = (pagerUid, SEntMan.GetComponent<CMUStockPagerComponent>(pagerUid));
            Assert.That(markets.GetPagerWearer(pagerUid), Is.EqualTo(worker));

            var goods = SProtoMan.EnumeratePrototypes<CMUMarketCommodityPrototype>()
                .Where(c => c.Kind == CMUMarketKind.Goods)
                .Select(c => c.ID)
                .OrderBy(id => id)
                .ToList();
            Assert.That(goods, Has.Count.GreaterThanOrEqualTo(3));
            var (held, rising, falling) = (goods[0], goods[1], goods[2]);

            var trader = markets.GetTrader((terminal, SEntMan.GetComponent<CMUMarketsTerminalComponent>(terminal)), terminal)!;
            Assert.That(markets.TryTrade(held, 1, true, trader, terminal, terminal), Is.Not.Null);
            var opportunity = Loc.GetString("cmu-stock-pager-opportunity", ("headline", "")).Trim();
            var newswire = Loc.GetString("cmu-stock-pager-newswire", ("headline", "")).Trim();

            // Something WY doesn't hold going up is worth knowing about.
            markets.BreakNews(rising, true);
            Assert.That(markets.GetRecentPages(pager).FirstOrDefault(), Does.StartWith(opportunity), "A rising story about something WY doesn't hold wasn't paged.");

            // Going down, it isn't.
            var count = markets.GetRecentPages(pager).Count;
            markets.BreakNews(falling, false);
            Assert.That(markets.GetRecentPages(pager), Has.Count.EqualTo(count), "A falling story about something WY doesn't hold was paged.");

            // Anything about what WY holds is, either way.
            markets.BreakNews(held, false);
            Assert.That(markets.GetRecentPages(pager).FirstOrDefault(), Does.StartWith(newswire), "A story about something WY holds wasn't paged.");

            SEntMan.DeleteEntity(pagerUid);
            SEntMan.DeleteEntity(worker);
        });
    }
}
