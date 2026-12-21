using System.Globalization;
using System.Linq;
using System.Text;
using Content.Server.Popups;
using Content.Shared._RMC14.Chat;
using Content.Shared.Chat;
using Content.Shared.CMU14.CorporateWork;
using Content.Shared.Examine;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server.CMU14.CorporateWork;

/// <summary>
///     Stock pagers. Each follows WY's share price and everything the company holds on the market:
///     it pages sharp one-minute moves, passes on major news with a pop-up, and shows the dividends
///     the company is collecting when examined.
/// </summary>
public sealed partial class CMUMarketsSystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedCMChatSystem _cmChat = default!;

    /// <summary>
    ///     How far up from the pager to look for its wearer: through the uniform it's clipped to,
    ///     or a bag it's in.
    /// </summary>
    private const int PagerWearerDepth = 4;

    /// <summary>
    ///     Dividends paid to the company's own account this round.
    /// </summary>
    private int _corporateDividends;

    /// <summary>
    ///     News waiting to go out to pagers, and when.
    /// </summary>
    private readonly List<PagerNews> _pagerNews = new();

    /// <param name="Live">From something that happened in the round, rather than the newswire.</param>
    /// <param name="Up">A newswire tip that the price is going up.</param>
    private sealed record PagerNews(TimeSpan Due, string Commodity, string Headline, bool Live, bool Up);

    private void InitializePagers()
    {
        SubscribeLocalEvent<CMUStockPagerComponent, ExaminedEvent>(OnPagerExamined);
    }

    private void ResetPagers()
    {
        _corporateDividends = 0;
        _pagerNews.Clear();
    }

    /// <summary>
    ///     Dividends paid to the company this round, and what its holdings pay each minute right now.
    /// </summary>
    public (int Collected, int PerMinute) GetCorporateDividends()
    {
        return (_corporateDividends, (int) MathF.Floor(HoldingsValue(CorporateAccount) * Dividend));
    }

    /// <summary>
    ///     The person carrying or wearing the pager, if a player has them.
    /// </summary>
    public EntityUid? GetPagerWearer(EntityUid pager)
    {
        var uid = Transform(pager).ParentUid;
        for (var i = 0; i < PagerWearerDepth && uid.IsValid(); i++)
        {
            if (HasComp<MapGridComponent>(uid) || HasComp<MapComponent>(uid))
                return null;

            if (HasComp<ActorComponent>(uid))
                return uid;

            uid = Transform(uid).ParentUid;
        }

        return null;
    }

    /// <summary>
    ///     What every pager follows: WY's own stock first, then everything the company holds.
    /// </summary>
    public List<string> GetPagerListings()
    {
        var listings = new List<string>();
        if (StockFor(CorporateForce) is { } corporate)
            listings.Add(corporate.Commodity.ID);

        if (_portfolios.TryGetValue(CorporateAccount, out var portfolio))
        {
            foreach (var (id, position) in portfolio.OrderBy(p => p.Key))
            {
                if (position.Held > 0 && !listings.Contains(id))
                    listings.Add(id);
            }
        }

        return listings;
    }

    /// <summary>
    ///     At each candle close, pages every listing the pagers follow that moved sharply in it.
    /// </summary>
    private void PageCandleMoves()
    {
        var corporate = StockFor(CorporateForce)?.Commodity.ID;
        var listings = GetPagerListings();
        var query = EntityQueryEnumerator<CMUStockPagerComponent>();
        while (query.MoveNext(out var uid, out var pager))
        {
            if (GetPagerWearer(uid) is not { } wearer)
                continue;

            var moves = new List<string>();
            foreach (var id in listings)
            {
                if (!_markets.TryGetValue(id, out var market) || market.Candles.Count == 0)
                    continue;

                var candle = market.Candles[^1];
                if (candle.Open <= 0)
                    continue;

                var change = (candle.Close - candle.Open) / candle.Open;
                var threshold = id == corporate ? pager.CorporateAlertChange : pager.AlertChange;
                if (MathF.Abs(change) < threshold)
                    continue;

                var kind = change > 0 ? "rising" : change <= -pager.CrashChange ? "crashing" : "falling";
                moves.Add(Loc.GetString($"cmu-stock-pager-{kind}",
                    ("symbol", market.Commodity.Symbol),
                    ("change", FormatChange(change)),
                    ("price", FormatPrice(candle.Close))));
            }

            if (moves.Count > 0)
                Page((uid, pager), wearer, Loc.GetString("cmu-stock-pager-alert", ("moves", string.Join("; ", moves))), false);
        }
    }

    /// <summary>
    ///     Queues a headline for the pagers. News from the round goes out at once; newswire tips go
    ///     out when the people they're for can read them (the company sees goods news as it breaks,
    ///     stock news reaches everyone together shortly before the move), so a pager never tips a
    ///     move early.
    /// </summary>
    private void QueuePagerNews(TimeSpan publishedAt, TimeSpan movesAt, string headline, CMUMarketKind kind, string commodity, bool up)
    {
        var live = publishedAt == movesAt;
        var due = live || kind == CMUMarketKind.Goods ? publishedAt : movesAt - CivilianNewsLead;
        _pagerNews.Add(new PagerNews(due, commodity, headline, live, up && !live));
        PageDueNews(_timing.CurTime);
    }

    /// <summary>
    ///     Pages the news that's due. Everything from the round is major news. From the newswire:
    ///     every story about what the pagers follow, and, for anything else, stories that it's going
    ///     up, as an opportunity to buy.
    /// </summary>
    private void PageDueNews(TimeSpan now)
    {
        if (_pagerNews.Count == 0 || _pagerNews.All(n => n.Due > now))
            return;

        var due = _pagerNews.Where(n => n.Due <= now).ToList();
        _pagerNews.RemoveAll(n => n.Due <= now);
        var listings = GetPagerListings();

        var query = EntityQueryEnumerator<CMUStockPagerComponent>();
        while (query.MoveNext(out var uid, out var pager))
        {
            if (GetPagerWearer(uid) is not { } wearer)
                continue;

            foreach (var news in due)
            {
                var followed = listings.Contains(news.Commodity);
                if (!news.Live && !followed && !news.Up)
                    continue;

                var label = news.Live ? "cmu-stock-pager-live" : followed ? "cmu-stock-pager-newswire" : "cmu-stock-pager-opportunity";
                Page((uid, pager), wearer, Loc.GetString(label, ("headline", news.Headline)), true);
            }
        }
    }

    private void Page(Entity<CMUStockPagerComponent> pager, EntityUid wearer, string message, bool popup)
    {
        _cmChat.ChatMessageToOne(message, wearer, ChatChannel.Notifications);
        if (popup)
            _popup.PopupEntity(FormattedMessage.RemoveMarkupPermissive(message), wearer, wearer, PopupType.Medium);

        _audio.PlayPvs(pager.Comp.Sound, pager);

        pager.Comp.Recent.Insert(0, message);
        if (pager.Comp.Recent.Count > CMUStockPagerComponent.RecentKept)
            pager.Comp.Recent.RemoveAt(pager.Comp.Recent.Count - 1);
    }

    /// <summary>
    ///     What a pager has paged lately, newest first.
    /// </summary>
    public IReadOnlyList<string> GetRecentPages(Entity<CMUStockPagerComponent> pager)
    {
        return pager.Comp.Recent;
    }

    private void OnPagerExamined(Entity<CMUStockPagerComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        if (!_started)
        {
            args.PushMarkup(Loc.GetString("cmu-stock-pager-examine-offline"));
            return;
        }

        var portfolio = _portfolios.GetValueOrDefault(CorporateAccount);
        var corporate = StockFor(CorporateForce)?.Commodity.ID;
        var text = new StringBuilder();
        var holdings = false;
        foreach (var id in GetPagerListings())
        {
            if (!_markets.TryGetValue(id, out var market))
                continue;

            if (id == corporate)
            {
                var open = market.Current.Open;
                text.AppendLine(Loc.GetString("cmu-stock-pager-examine-corporate",
                    ("symbol", market.Commodity.Symbol),
                    ("price", FormatPrice(market.Price)),
                    ("change", FormatChange(open > 0 ? (market.Price - open) / open : 0))));
            }

            if (portfolio?.GetValueOrDefault(id) is not { Held: > 0 } position)
                continue;

            holdings = true;
            var value = position.Held * market.Price;
            text.AppendLine(Loc.GetString("cmu-stock-pager-examine-holding",
                ("symbol", market.Commodity.Symbol),
                ("held", position.Held),
                ("price", FormatPrice(market.Price)),
                ("gain", FormatChange(position.CostBasis > 0 ? (value - position.CostBasis) / position.CostBasis : 0))));
        }

        var (collected, perMinute) = GetCorporateDividends();
        text.AppendLine(holdings
            ? Loc.GetString("cmu-stock-pager-examine-dividends", ("perMinute", perMinute), ("collected", collected))
            : Loc.GetString("cmu-stock-pager-examine-no-holdings", ("collected", collected)));

        if (ent.Comp.Recent.Count > 0)
            text.AppendLine(Loc.GetString("cmu-stock-pager-examine-last", ("page", ent.Comp.Recent[0])));

        args.PushMarkup(text.ToString().TrimEnd());
    }

    private static string FormatChange(float change)
    {
        return (change * 100).ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + "%";
    }

    private static string FormatPrice(float price)
    {
        return price.ToString("0.00", CultureInfo.InvariantCulture);
    }
}
