using Content.Server.CMU14.Ops.ThirdParty;
using Content.Shared.CMU14.Threats;
using Content.Shared.GameTicking;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server.CMU14.CorporateRelations;

/// <summary>
///     Raised (broadcast) when WY research makes a monster: an experiment applicator seeds a biomorph
///     or a bloodburster in a test subject, or a subject becomes a lab-made Wendigo.
///     <paramref name="Kind"/> names the kind of monster, e.g. "Bloodburster", "Biomorph", "Wendigo".
/// </summary>
[ByRefEvent]
public readonly record struct CMUResearchMonsterMadeEvent(EntityUid Subject, string Kind);

/// <summary>
///     Lasalle Bionational watches what WY does in its labs. The first time WY research makes each
///     kind of monster there's a chance Lasalle sends its strike team after the company. Making more of
///     a kind it already has doesn't roll again, so breeding monsters is never a sure way to bring them
///     in, and the team comes at most once a round.
/// </summary>
public sealed class CMULasalleStrikeSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ThirdPartySystem _thirdParty = default!;

    public const string StrikeTeam = "CMULasalleStrikeTeam";

    /// <summary>
    ///     The chance the first monster of each kind WY research makes brings in the strike team.
    /// </summary>
    public const float Chance = 0.15f;

    private bool _called;
    private int _monstersMade;
    private readonly HashSet<string> _rolledKinds = new();

    /// <summary>
    ///     Whether the strike team has been sent this round.
    /// </summary>
    public bool Called => _called;

    /// <summary>
    ///     How many monsters WY research has made this round.
    /// </summary>
    public int MonstersMade => _monstersMade;

    /// <summary>
    ///     The kinds of monster WY research has already made this round, each of which got its roll.
    /// </summary>
    public IReadOnlySet<string> RolledKinds => _rolledKinds;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUResearchMonsterMadeEvent>(OnMonsterMade);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _called = false;
            _monstersMade = 0;
            _rolledKinds.Clear();
        });
    }

    private void OnMonsterMade(ref CMUResearchMonsterMadeEvent args)
    {
        _monstersMade++;

        // Only the first of each kind rolls.
        if (_rolledKinds.Add(args.Kind))
            TryCallStrikeTeam(_random.Prob(Chance));
    }

    /// <summary>
    ///     Sends the strike team if <paramref name="roll"/> came up and it hasn't been sent this round.
    ///     Returns whether this call sent it.
    /// </summary>
    public bool TryCallStrikeTeam(bool roll)
    {
        if (_called || !roll ||
            !_prototypes.TryIndex<ThirdPartyPrototype>(StrikeTeam, out var party) ||
            !_prototypes.TryIndex(party.PartySpawn, out var spawn))
        {
            return false;
        }

        _called = true;
        _thirdParty.SpawnThirdParty(party, spawn, false);
        return true;
    }
}
