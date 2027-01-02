using Content.Shared._RMC14.Marines.Roles.Ranks;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Roles.Ranks;

/// <summary>
///     The rank an ID card was issued with. Rank-locked consoles go by the card someone carries, not
///     the person, so the rank travels with the ID.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(CMUIdCardRankSystem))]
public sealed partial class CMUIdCardRankComponent : Component
{
    [DataField, AutoNetworkedField]
    public ProtoId<RankPrototype>? Rank;
}

/// <summary>
///     Raised on a mob after its rank is set, or cleared (null).
/// </summary>
[ByRefEvent]
public readonly record struct CMURankSetEvent(ProtoId<RankPrototype>? Rank);
