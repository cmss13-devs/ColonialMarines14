using Content.Server.CMU14.CorporateWork;
using Content.Shared.CMU14.Threats;

namespace Content.Server.CMU14.CorporateRelations;

/// <summary>
///     Head office notices when the colony site lets WY's share price slide. If it falls far enough
///     from the round's high, the Directorate sends its Internal Affairs team to audit the site.
///     Pulling out of the colony doesn't count: that's head office's own decision.
/// </summary>
public sealed partial class CMUCorporateRelationsSystem
{
    /// <summary>
    ///     The Internal Affairs team. Never bought from the corporate console; only sent by head office.
    /// </summary>
    public const string InternalAffairsTeam = "CMUWYInternalAffairsTeam";

    /// <summary>
    ///     How far below its highest close this round WY's stock has to fall to bring in Internal Affairs.
    /// </summary>
    public const float InternalAffairsStockDrop = 0.35f;

    private bool _internalAffairsCalled;

    /// <summary>
    ///     Whether head office has sent Internal Affairs this round.
    /// </summary>
    public bool InternalAffairsCalled => _internalAffairsCalled;

    private void InitializeInternalAffairs()
    {
        SubscribeLocalEvent<CMUMarketsCandleClosedEvent>(OnCandleClosed);
    }

    private void OnCandleClosed(ref CMUMarketsCandleClosedEvent args)
    {
        CheckCompanyStock();
    }

    /// <summary>
    ///     Sends Internal Affairs, once a round, if WY's stock has fallen too far from its high.
    ///     Returns whether this call sent them.
    /// </summary>
    public bool CheckCompanyStock()
    {
        if (_internalAffairsCalled || _withdrawn || WithdrawalPending)
            return false;

        if (_markets.GetPrice(CompanyStock) is not { } price ||
            _markets.GetPeak(CompanyStock) is not { } peak ||
            price > peak * (1 - InternalAffairsStockDrop))
        {
            return false;
        }

        if (!_prototypes.TryIndex<ThirdPartyPrototype>(InternalAffairsTeam, out var party) ||
            !_prototypes.TryIndex(party.PartySpawn, out var spawn))
        {
            return false;
        }

        _internalAffairsCalled = true;
        _thirdParty.SpawnThirdParty(party, spawn, false, overrideDropship: true);
        _markets.PublishNews(CompanyStock, Loc.GetString("cmu-markets-news-internal-affairs",
            ("percent", (int) MathF.Round((1 - price / peak) * 100))));
        return true;
    }
}
