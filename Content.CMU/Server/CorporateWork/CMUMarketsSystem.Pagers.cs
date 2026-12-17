using System.Globalization;
using System.Linq;
using System.Text;
using Content.Shared._RMC14.Chat;
using Content.Shared.Chat;
using Content.Shared.Examine;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;

namespace Content.Server.CMU14.CorporateWork;

/// <summary>
///     Stock pagers. Each follows the company's own stock and whatever the wearer's bank account
///     holds, paging a sharp one-minute move or a story that makes the newswire.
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

    private void InitializePagers()
    {
        SubscribeLocalEvent<CMUStockPagerComponent, ExaminedEvent>(OnPagerExamined);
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
    ///     The listings a pager worn by <paramref name="wearer"/> follows: the company's own stock
    ///     first, then everything the wearer's account holds.
    /// </summary>
    public List<string> GetPagerListings(EntityUid? wearer)
    {
        var listings = new List<string>();
        if (StockFor(CorporateForce) is { } corporate)
            listings.Add(corporate.Commodity.ID);

        if (wearer != null && PagerPortfolio(wearer.Value) is { } portfolio)
        {
            foreach (var (id, position) in portfolio.OrderBy(p => p.Key))
            {
                if (position.Held > 0 && !listings.Contains(id))
                    listings.Add(id);
            }
        }

        return listings;
    }

    private Dictionary<string, Position>? PagerPortfolio(EntityUid wearer)
    {
        if (!_idCard.TryFindIdCard(wearer, out var card) || card.Comp.AccountNumber == 0)
            return null;

        return _portfolios.GetValueOrDefault(BankPrefix + card.Comp.AccountNumber);
    }

    /// <summary>
    ///     At each candle close, pages every listing a pager follows that moved sharply in it.
    /// </summary>
    private void PageCandleMoves()
    {
        var corporate = StockFor(CorporateForce)?.Commodity.ID;
        var query = EntityQueryEnumerator<CMUStockPagerComponent>();
        while (query.MoveNext(out var uid, out var pager))
        {
            if (GetPagerWearer(uid) is not { } wearer)
                continue;

            var moves = new List<string>();
            foreach (var id in GetPagerListings(wearer))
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
                Page((uid, pager), wearer, Loc.GetString("cmu-stock-pager-alert", ("moves", string.Join("; ", moves))));
        }
    }

    /// <summary>
    ///     Passes a newswire story on to every pager that follows <paramref name="commodity"/>.
    /// </summary>
    private void PageNews(string commodity, string headline)
    {
        var query = EntityQueryEnumerator<CMUStockPagerComponent>();
        while (query.MoveNext(out var uid, out var pager))
        {
            if (GetPagerWearer(uid) is not { } wearer || !GetPagerListings(wearer).Contains(commodity))
                continue;

            Page((uid, pager), wearer, Loc.GetString("cmu-stock-pager-news", ("headline", headline)));
        }
    }

    private void Page(Entity<CMUStockPagerComponent> pager, EntityUid wearer, string message)
    {
        _cmChat.ChatMessageToOne(message, wearer, ChatChannel.Notifications);
        _audio.PlayPvs(pager.Comp.Sound, pager);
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

        var wearer = GetPagerWearer(ent);
        var portfolio = wearer == null ? null : PagerPortfolio(wearer.Value);
        var corporate = StockFor(CorporateForce)?.Commodity.ID;
        var text = new StringBuilder();
        foreach (var id in GetPagerListings(wearer))
        {
            if (!_markets.TryGetValue(id, out var market))
                continue;

            var open = market.Current.Open;
            var change = open > 0 ? (market.Price - open) / open : 0;
            if (id == corporate)
            {
                text.AppendLine(Loc.GetString("cmu-stock-pager-examine-corporate",
                    ("symbol", market.Commodity.Symbol),
                    ("price", FormatPrice(market.Price)),
                    ("change", FormatChange(change))));
            }

            if (portfolio?.GetValueOrDefault(id) is not { Held: > 0 } position)
                continue;

            var value = position.Held * market.Price;
            var gain = position.CostBasis > 0 ? (value - position.CostBasis) / position.CostBasis : 0;
            text.AppendLine(Loc.GetString("cmu-stock-pager-examine-holding",
                ("symbol", market.Commodity.Symbol),
                ("held", position.Held),
                ("price", FormatPrice(market.Price)),
                ("gain", FormatChange(gain))));
        }

        if (portfolio == null || portfolio.All(p => p.Value.Held <= 0))
            text.AppendLine(Loc.GetString("cmu-stock-pager-examine-no-holdings"));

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
